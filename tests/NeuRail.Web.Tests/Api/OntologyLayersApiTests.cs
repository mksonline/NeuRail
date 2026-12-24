using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>What people said on a map's sources, as the editor gets it (R6.12): the layers, and the names they gave.</summary>
public sealed class OntologyLayersApiTests : IAsyncLifetime
{
    private const string People = "name: People\nclasses:\n  Person:\n    slots: [name]\n    annotations: { neurail.source: \"$store:Data\", neurail.table: people.csv }\nslots:\n  name: {}\n";

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var data = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(data);
        await File.WriteAllTextAsync(Path.Join(data, "people.csv"), "pid,nm\n1,Ana\n2,Bo\n", Ct);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".csv"]), Ct)).StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Get_NobodyEditedItsSources_HasNoLayers()
    {
        await SayAsync("other.csv", new SourceEdits { Name = "Other" });
        var ontology = await CreateAsync(People);

        Assert.Null(ontology.Layers);
        Assert.Null((await GetAsync(ontology.Id)).Layers);
    }

    [Fact]
    public async Task Get_ItsSourceWasEdited_GivesTheLayersAndLeavesTheDocument()
    {
        await SayAsync("people.csv", new SourceEdits { Description = "One person", Columns = new Dictionary<string, ColumnEdit> { ["name"] = new() { Label = Sensitivity.Confidential } } });

        var ontology = await GetAsync((await CreateAsync(People)).Id);

        Assert.Equal(People, ontology.Document);
        var used = OntologyLayers.Over(OntologySerializer.Read(ontology.Document).Document!, OntologySerializer.Read(ontology.Layers!).Document!);
        Assert.Equal("One person", used.Classes["Person"].Description);
        Assert.Equal("confidential", used.SlotOf("Person", "name")!.Annotation(OntologyAnnotations.Sensitivity));
    }

    [Fact]
    public async Task Refresh_AnEmptyOntology_TakesTheNamesPeopleGave()
    {
        await SayAsync("people.csv", new SourceEdits { Name = "Colleague", Status = SourceEdits.Confirmed, Columns = new Dictionary<string, ColumnEdit> { ["nm"] = new() { Name = "called" } } });
        var created = await CreateAsync(string.Empty);

        var response = await _client.PostAsJsonAsync($"api/v1/ontologies/{created.Id}/refresh-suggestions", new OntologyRefreshDto([new("$store:Data", "people.csv")]), Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var refreshed = (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var document = OntologySerializer.Read(refreshed.Document).Document!;
        Assert.Equal(["Colleague"], document.Classes.Keys);
        Assert.True(document.Classes["Colleague"].IsConfirmed);
        Assert.Equal("nm", document.SlotOf("Colleague", "called")!.Annotation(OntologyAnnotations.Column));
        // The guess has them too, so the map isn't marked as changed for them, now or when it is opened again.
        Assert.Equal(["Colleague"], OntologySerializer.Read(refreshed.Suggested!).Document!.Classes.Keys);
        Assert.Equal(refreshed.Suggested, (await GetAsync(created.Id)).Suggested);
    }

    [Fact]
    public async Task Check_AQueryOfAColumnItsSourceTurnedOff_IsRefused()
    {
        var database = new CredentialInputDto(
            "Ledger", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "people.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
        await CreateAsync(People.Replace("\"$store:Data\", neurail.table: people.csv", "Ledger, neurail.table: People, neurail.status: confirmed", StringComparison.Ordinal));
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "People");
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                new WidgetNode
                {
                    Id = "people",
                    Type = "flowchemy.data-table",
                    Version = 1,
                    Position = new Position(0, 0),
                    Properties = new JsonObject { ["connection"] = "Ledger", ["query"] = "SELECT name FROM People", ["ontology"] = "$onto:People" },
                },
            ],
        };

        Assert.DoesNotContain(await CodesAsync(), code => code.StartsWith("FCH74", StringComparison.Ordinal));
        await SayAsync("People", new SourceEdits { Columns = new Dictionary<string, ColumnEdit> { ["name"] = new() { Status = SourceEdits.Hidden } } }, "Ledger");
        Assert.Contains(IssueCodes.QueryOutsideOntology, await CodesAsync());

        async Task<List<string>> CodesAsync()
        {
            var response = await _client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/check", new CheckRequestDto(workflow), Ct);
            return [.. (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!.Issues.Select(issue => issue.Issue.Code)];
        }
    }

    private async Task<OntologyDto> CreateAsync(string document)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, document), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private async Task<OntologyDto> GetAsync(Guid id) => (await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{id}", Ct))!;

    private async Task SayAsync(string file, SourceEdits edits, string source = "$store:Data")
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var key = OntologyTableKey.Of(source, file);
        db.SourceEdits.Add(new SourceEdit
        {
            Id = Guid.NewGuid(),
            WorkspaceId = await db.DocumentStores.IgnoreQueryFilters().Select(store => store.WorkspaceId).SingleAsync(Ct),
            Source = key.Source,
            Table = key.Table,
            Object = file,
            SourceName = source,
            Name = file,
            Edits = edits.Write(),
            Version = 1,
        });
        await db.SaveChangesAsync(Ct);
    }
}
