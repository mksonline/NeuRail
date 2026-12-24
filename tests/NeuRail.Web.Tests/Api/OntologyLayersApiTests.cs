using System.Net;
using System.Net.Http.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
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

    private async Task<OntologyDto> CreateAsync(string document)
    {
        var response = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, document), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
    }

    private async Task<OntologyDto> GetAsync(Guid id) => (await _client.GetFromJsonAsync<OntologyDto>($"api/v1/ontologies/{id}", Ct))!;

    private async Task SayAsync(string file, SourceEdits edits)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var key = OntologyTableKey.Of("$store:Data", file);
        db.SourceEdits.Add(new SourceEdit
        {
            Id = Guid.NewGuid(),
            WorkspaceId = await db.DocumentStores.IgnoreQueryFilters().Select(store => store.WorkspaceId).SingleAsync(Ct),
            Source = key.Source,
            Table = key.Table,
            Object = file,
            SourceName = "$store:Data",
            Name = file,
            Edits = edits.Write(),
            Version = 1,
        });
        await db.SaveChangesAsync(Ct);
    }
}
