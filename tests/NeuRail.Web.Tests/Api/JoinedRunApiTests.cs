using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A joined table over HTTP (R6.13, demo step 5): employees from a database with their department, its place from a CSV
/// file and their photo from a folder, and no Confidential value in anything the run gives or keeps.
/// </summary>
public sealed class JoinedRunApiTests : IAsyncLifetime
{
    private const string Pay = "93417.55";
    private const string Badge = "BX77031";
    private const string Alarm = "alarm-5519";

    // The badge is Confidential and the photos are named after it, so a photo's place is Confidential too.
    private const string Ontology = """
        id: https://neurail.local/onto/hr
        name: Hr
        classes:
          Employee:
            slots: [EmpID, name, salary, badge, department, photo]
            annotations: { neurail.source: HrDb, neurail.table: Employees, neurail.status: confirmed }
          Department:
            slots: [id, name, location]
            annotations: { neurail.source: HrDb, neurail.table: Departments, neurail.status: confirmed }
          Location:
            slots: [code, city, alarm]
            annotations: { neurail.source: "$store:HR", neurail.table: locations.csv, neurail.status: confirmed }
          Photo:
            slots: [file_name, link]
            annotations: { neurail.source: "$store:HR", neurail.table: photos/, neurail.status: confirmed }
        slots:
          EmpID: { identifier: true, range: integer }
          id: { identifier: true, range: integer }
          code: { identifier: true }
          file_name: { identifier: true, annotations: { neurail.column: name } }
          name: {}
          city: {}
          link: {}
          salary: { annotations: { neurail.sensitivity: confidential } }
          badge: { annotations: { neurail.sensitivity: confidential } }
          alarm: { annotations: { neurail.sensitivity: confidential } }
          department: { range: Department, annotations: { neurail.column: DeptID, neurail.status: confirmed } }
          location: { range: Location, annotations: { neurail.column: LocCode, neurail.status: confirmed } }
          photo: { range: Photo, annotations: { neurail.column: badge, neurail.status: confirmed } }
        """;

    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var data = Path.Join(_factory.DocumentsDirectory, "HR");
        Directory.CreateDirectory(Path.Join(data, "photos"));
        await File.WriteAllTextAsync(Path.Join(data, "locations.csv"), $"code,city,alarm\nOSL,Oslo,{Alarm}\n", Ct);
        await File.WriteAllBytesAsync(Path.Join(data, "photos", Badge + ".jpg"), [0xFF, 0xD8, 0xFF], Ct);
        CreateDb(Path.Join(data, "hr.db"));
        await CreatedAsync("api/v1/document-stores", new DocumentStoreInputDto("HR", null, DocumentStoreKind.Local, "Documents", "HR", true, false, [".db", ".csv", ".jpg"]));
        await CreatedAsync("api/v1/credentials", new CredentialInputDto(
            "HrDb", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:HR", ["path"] = "hr.db" }, new Dictionary<string, string?>()));
        await CreatedAsync("api/v1/ontologies", new OntologyInputDto("Hr", null, OntologyFormat.Yaml, Ontology.ReplaceLineEndings("\n")));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_AcrossADatabaseAFileAndAFolder_JoinsAndLeaksNothing()
    {
        var events = await RunAsync("""
            { "id": "map", "type": "flowchemy.data-map", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "ontologyName": "$onto:Hr", "rowsOf": "Employee" } },
            { "id": "shown", "type": "flowchemy.brief", "version": 2, "position": { "x": 300, "y": 0 }, "properties": { "brief": "{input}" } }
            """, """{ "from": "map.joined", "to": "shown.input" }""");

        AssertSucceeded(events);
        var stream = string.Join("\n", events.Select(each => JsonSerializer.Serialize(each, JsonSerializerOptions.Web)));
        var run = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
        var stored = await _client.GetStringAsync($"api/v1/runs/{run.Id}", Ct);

        // Elena's row found her department, its city and her photo; Tom's found none and stayed.
        var shown = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "map").Outputs.Single(output => output.PortId == "joined").Text;
        Assert.Contains("| Elena | •••• | •••• | 1 | Sales | •••• | OSL | Oslo | •••• |", shown, StringComparison.Ordinal);
        Assert.Contains("| Tom |", shown, StringComparison.Ordinal);
        Assert.Contains(events.OfType<TraceRaised>(), trace => trace.Entry.Message.Contains("photo → Photo: 1 of 2", StringComparison.Ordinal));
        foreach (var (where, text) in new[] { ("events", stream), ("stored run", stored) })
        {
            foreach (var secret in new[] { Pay, Badge, Alarm })
            {
                Assert.False(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{secret} leaked through the {where}.");
            }
        }
    }

    [Fact]
    public async Task Run_AWorkflowFromBeforeM21_ReadsNoRows()
    {
        var events = await RunAsync("""
            { "id": "people", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "connection": "HrDb", "tableName": "Employees", "ontology": "$onto:Hr" } },
            { "id": "map", "type": "flowchemy.data-map", "version": 1, "position": { "x": 300, "y": 0 }, "properties": { "ontologyName": "$onto:Hr" } }
            """, """{ "from": "people.source", "to": "map.tables" }""");

        AssertSucceeded(events);
        var map = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "map");
        Assert.Equal("ontology", Assert.Single(map.Outputs).PortId);
        Assert.DoesNotContain(events.OfType<TraceRaised>(), trace => trace.WidgetId == "map");
    }

    private static void AssertSucceeded(List<RunEvent> events) =>
        Assert.True(Assert.IsType<RunCompleted>(events[^1]).Status == RunStatus.Succeeded, string.Join("\n", events.OfType<WidgetFailed>().Select(failed => JsonSerializer.Serialize(failed, JsonSerializerOptions.Web))));

    private async Task CreatedAsync<T>(string path, T input)
    {
        var response = await _client.PostAsJsonAsync(path, input, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<RunEvent>> RunAsync(string widgets, string links)
    {
        var workflow = ProjectSerializer.Read(
            $$"""{ "format": "flowchemy.project", "formatVersion": 1, "name": "Hr", "workflows": [ { "id": "main", "name": "Main", "widgets": [ {{widgets}} ], "links": [ {{links}} ] } ] }""").Project!.Workflows[0];
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Hr");
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{project}/workflows/main/runs", new RunRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }

    private static void CreateDb(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE Employees (EmpID INTEGER PRIMARY KEY, name TEXT, salary TEXT, badge TEXT, DeptID INTEGER);
            CREATE TABLE Departments (id INTEGER PRIMARY KEY, name TEXT, LocCode TEXT);
            INSERT INTO Employees VALUES (101, 'Elena', '{Pay}', '{Badge}', 1), (102, 'Tom', '1.00', 'BX1', 9);
            INSERT INTO Departments VALUES (1, 'Sales', 'OSL');
            """;
        command.ExecuteNonQuery();
    }
}
