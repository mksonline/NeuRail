using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>A Data Table's kept result is used again only while what decides it is the same (R6.5): the file, and the ontology it names.</summary>
public sealed class TableReuseApiTests : IAsyncLifetime
{
    private const string People = """
        id: https://neurail.local/onto/people
        name: People
        classes:
          Person:
            slots: [name, team]
            annotations: { neurail.source: "$store:Data", neurail.table: people.csv, neurail.status: confirmed }
        slots:
          name: {}
          team: { annotations: { neurail.sensitivity: internal } }
        """;

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var data = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(data);
        await File.WriteAllTextAsync(Path.Join(data, "people.csv"), "name,team\nAna,Blue\nBo,Red\n", Ct);
        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, Client.Api.DocumentStoreKind.Local, "Documents", "Data", false, false, [".csv"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_TheOntologyRaisedALabel_ReadsTheFileAgainAndMasksIt()
    {
        var text = People.ReplaceLineEndings("\n");
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, text), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ontology = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "People");
        await RunAsync(project);
        var kept = await RunAsync(project);

        var saved = await _client.PutAsJsonAsync(
            $"api/v1/ontologies/{ontology.Id}", new OntologyInputDto("People", null, OntologyFormat.Yaml, text.Replace("sensitivity: internal", "sensitivity: confidential", StringComparison.Ordinal), ontology.Version), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = await RunAsync(project);

        Assert.True(kept.FromCache, $"{kept.Why?.Kind}: {string.Join(", ", kept.Why?.Changed ?? [])}");
        Assert.Contains("Blue", kept.Outputs[0].Text, StringComparison.Ordinal);
        Assert.False(after.FromCache);
        Assert.DoesNotContain("Blue", after.Outputs[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_AnotherReadFoundATag_ReadsTheFileAgainAndMasksIt()
    {
        // Two emails say too little for a tag; the sheet's third makes the column one.
        var path = Path.Join(_factory.DocumentsDirectory, "Data", "people.csv");
        await File.WriteAllTextAsync(path, "name,contact\nAna,ana@example.com\nBo,bo@example.com\n", Ct);
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Tags");
        var first = await RunAsync(project, ontology: null);
        var kept = await RunAsync(project, ontology: null);

        await TagAsync("people.csv", "contact");
        var after = await RunAsync(project, ontology: null);
        var again = await RunAsync(project, ontology: null);

        Assert.Contains("ana@example.com", first.Outputs[0].Text, StringComparison.Ordinal);
        Assert.True(kept.FromCache);
        Assert.False(after.FromCache);
        Assert.Equal(["source-tags"], after.Why!.Changed);
        Assert.DoesNotContain("example.com", after.Outputs[0].Text, StringComparison.Ordinal);
        Assert.True(again.FromCache);
    }

    [Fact]
    public async Task Run_ItsSourceWasEdited_ReadsTheFileAgain()
    {
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("People", null, OntologyFormat.Yaml, People.ReplaceLineEndings("\n")), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "People");
        await RunAsync(project);
        var kept = await RunAsync(project);

        await TurnOffAsync("people.csv", "team");
        var after = await RunAsync(project);
        var again = await RunAsync(project);

        Assert.True(kept.FromCache);
        Assert.Contains("Blue", kept.Outputs[0].Text, StringComparison.Ordinal);
        Assert.False(after.FromCache);
        Assert.DoesNotContain("Blue", after.Outputs[0].Text, StringComparison.Ordinal);
        Assert.Contains("Ana", after.Outputs[0].Text, StringComparison.Ordinal);
        Assert.True(again.FromCache);
    }

    private async Task TurnOffAsync(string path, string column)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var row = await db.SourceDescriptions.IgnoreQueryFilters().SingleAsync(row => row.Name == path, Ct);
        db.SourceEdits.Add(new SourceEdit
        {
            Id = Guid.NewGuid(),
            WorkspaceId = row.WorkspaceId,
            Source = row.Source,
            Table = row.Table,
            Object = row.Object,
            SourceName = row.SourceName,
            Name = row.Name,
            Edits = new SourceEdits { Columns = new Dictionary<string, ColumnEdit>(StringComparer.Ordinal) { [column] = new() { Status = SourceEdits.Hidden } } }.Write(),
            Version = 1,
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task TagAsync(string path, string column)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var row = await db.SourceDescriptions.IgnoreQueryFilters().SingleAsync(row => row.Name == path, Ct);
        await scope.ServiceProvider.GetRequiredService<SourceDescriptionStore>().SaveAsync(
            row.WorkspaceId, new SourceStructure(row.SourceName, row.Name, DescribedColumn.Read(row.Columns), IsFile: true), new FoundTags([column], ValuesSeen: true), isFresh: false, Ct);
    }

    private async Task<WidgetSucceeded> RunAsync(Guid project, string? ontology = "$onto:People")
    {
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
                    Properties = new JsonObject { ["store"] = "$store:Data", ["path"] = "people.csv", ["ontology"] = ontology },
                },
            ],
        };
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/runs", new RunRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        WidgetSucceeded? step = null;
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            step = JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web) as WidgetSucceeded ?? step;
        }

        return step!;
    }
}
