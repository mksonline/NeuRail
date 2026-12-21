using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Iteration 2 demo steps 8–10 through the real app: Data Source over a contracts folder → Extract → Calculate with
/// Data Table on <c>invoices.db</c> → Chart → Spreadsheet Writer → Save to Store in a Reports store; and Calculate over two Data Tables
/// (<c>invoices.db</c> and a <c>sales.csv</c> with a client column).
/// </summary>
public sealed class AnalysisDemoApiTests : IAsyncLifetime
{
    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public AnalysisDemoApiTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var documents = _factory.DocumentsDirectory;
        foreach (var folder in new[] { "Contracts", "Data", "Reports" })
        {
            Directory.CreateDirectory(Path.Join(documents, folder));
        }

        await File.WriteAllTextAsync(Path.Join(documents, "Contracts", "acme.md"), "# Acme services\nClient: Acme\nValue: CAD 500.00\nEnds: 2027-03-31", Ct);
        await File.WriteAllTextAsync(Path.Join(documents, "Contracts", "globex.md"), "# Globex cleaning\nClient: Globex\nThe value is set each year.", Ct);
        await File.WriteAllTextAsync(Path.Join(documents, "Data", "sales.csv"), "client,region,amount\nAcme,North,1200.50\nGlobex,South,900\nAcme,North,300\n", Ct);
        CreateInvoicesDb(Path.Join(documents, "Data", "invoices.db"));
        await CreateStoreAsync("Contracts", "Contracts", canAdd: false, null);
        await CreateStoreAsync("Data", "Data", canAdd: false, [".db", ".csv"]);
        await CreateStoreAsync("Reports", "Reports", canAdd: true, null);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Echo"), Ct)).StatusCode);
        var database = new CredentialInputDto(
            "Invoices", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "invoices.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_ExtractCalculateChartAndSpreadsheet_SavesTheSummary()
    {
        _model.ReplyWith(
            """{"rows":[{"client":{"value":"Acme","line":2},"valueCad":{"value":500,"line":3},"endDate":{"value":"2027-03-31","line":4}}]}""",
            """{"rows":[{"client":{"value":"Globex","line":2},"valueCad":null,"endDate":null}]}""");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Contracts and invoices");

        var events = await RunAsync(projectId, AnalysisWorkflow);

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var empty = Assert.Single(events.OfType<IssueRaised>(), raised => raised.Issue.Code == IssueCodes.EmptyCitedValues);
        Assert.Equal("extract", empty.WidgetId);
        Assert.Contains("2 of 6 values", empty.Issue.Message, StringComparison.Ordinal);
        var chart = Assert.Single(events.OfType<ResultPublished>(), published => published.DataType == "chart");
        var spec = ((JsonElement)chart.Value!).GetProperty("spec");
        Assert.Equal(["Acme", "Globex"], spec.GetProperty("labels").EnumerateArray().Select(label => label.GetString()));
        Assert.Equal(299.5m, spec.GetProperty("series")[0].GetProperty("values")[0].GetDecimal());
        Assert.StartsWith("<svg", ((JsonElement)chart.Value!).GetProperty("svg").GetString(), StringComparison.Ordinal);
        var saved = Path.Join(_factory.DocumentsDirectory, "Reports", "summary.xlsx");
        Assert.True(File.Exists(saved));
        Assert.Equal("PK"u8.ToArray(), (await File.ReadAllBytesAsync(saved, Ct))[..2]);
    }

    [Fact]
    public async Task Run_AgainWithANewContract_AsksTheModelOnlyAboutTheNewOne()
    {
        _model.ReplyWith(
            """{"rows":[{"client":{"value":"Acme","line":2},"valueCad":{"value":500,"line":3},"endDate":{"value":"2027-03-31","line":4}}]}""",
            """{"rows":[{"client":{"value":"Globex","line":2},"valueCad":null,"endDate":null}]}""",
            """{"rows":[{"client":{"value":"Initech","line":2},"valueCad":{"value":75,"line":3},"endDate":null}]}""");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Contracts and invoices");
        await RunAsync(projectId, AnalysisWorkflow);
        await File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Contracts", "initech.md"), "# Initech\nClient: Initech\nValue: CAD 75", Ct);

        var events = await RunAsync(projectId, AnalysisWorkflow);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Equal(3, _model.Sent.Count); // Acme and Globex come from their frozen extractions (DEC-092)
        var extracted = Assert.Single(events.OfType<WidgetSucceeded>(), succeeded => succeeded.WidgetId == "extract");
        var rows = Assert.Single(extracted.Outputs).Text;
        Assert.Contains("Acme", rows, StringComparison.Ordinal);
        Assert.Contains("Globex", rows, StringComparison.Ordinal);
        Assert.Contains("Initech", rows, StringComparison.Ordinal);
        var storage = (await _client.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!;
        Assert.Contains(storage.Items, item => item.WidgetId == "extract" && item.Folder == "inferences" && item.Kind == "facts" && item.Count == 3);
        Assert.Contains(storage.Items, item => item.WidgetId == "chart" && item.Folder == "renders" && item.Kind == "preview");
        Assert.Contains(storage.Items, item => item.WidgetId == "source" && item.Folder == "sources" && item.Kind == "parsed");
    }

    [Fact]
    public async Task Run_CalculateOverTwoDataTables_JoinsSalesToInvoicesByClient()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Sales and invoices");

        var events = await RunAsync(projectId, SalesWorkflow);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var calculated = Assert.Single(events.OfType<WidgetSucceeded>(), succeeded => succeeded.WidgetId == "calc");
        var preview = Assert.Single(calculated.Outputs).Text;
        Assert.Contains("| Acme | 3001 | 401 |", preview, StringComparison.Ordinal); // a match pairs each sale with each invoice, as a SQL join does: (1200.5 + 300) × 2 and (120.5 + 80) × 2
        Assert.Contains("| Globex | 900 | 200 |", preview, StringComparison.Ordinal);
    }

    private static WorkflowDocument AnalysisWorkflow { get; } = Workflow(
        """
        { "id": "source", "type": "flowchemy.data-source", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "store": "$store:Contracts" } },
        { "id": "extract", "type": "flowchemy.extract", "version": 1, "position": { "x": 300, "y": 0 }, "properties": {
            "credential": "Echo", "model": "echo", "name": "Contracts",
            "fields": { "client": "text: the client's name", "valueCad": "number: the contract's value in CAD", "endDate": "date: when it ends" } } },
        { "id": "invoices", "type": "flowchemy.data-table", "version": 1, "position": { "x": 300, "y": 200 }, "properties": { "connection": "Invoices", "tableName": "Invoices" } },
        { "id": "calc", "type": "flowchemy.calculate", "version": 1, "position": { "x": 600, "y": 0 }, "properties": {
            "matches": "Contracts.client = Invoices.client", "groupBy": "Contracts.client",
            "formulas": { "Billed": "sum(Invoices.amount)", "Remaining": "if(valueCad == null, null, valueCad - Billed)" }, "name": "Summary" } },
        { "id": "chart", "type": "flowchemy.chart", "version": 1, "position": { "x": 900, "y": 0 }, "properties": { "values": "Remaining" } },
        { "id": "sheet", "type": "flowchemy.spreadsheet-writer", "version": 2, "position": { "x": 900, "y": 200 }, "properties": { "fileName": "summary" } },
        { "id": "save", "type": "flowchemy.save-to-store", "version": 1, "position": { "x": 1200, "y": 200 }, "properties": { "store": "$store:Reports" } }
        """,
        """
        { "from": "source.documents", "to": "extract.documents" },
        { "from": "extract.table", "to": "calc.tables" },
        { "from": "invoices.table", "to": "calc.tables" },
        { "from": "calc.result", "to": "chart.table" },
        { "from": "calc.result", "to": "sheet.tables" },
        { "from": "extract.table", "to": "sheet.tables" },
        { "from": "sheet.file", "to": "save.files" }
        """);

    private static WorkflowDocument SalesWorkflow { get; } = Workflow(
        """
        { "id": "sales", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "store": "$store:Data", "path": "sales.csv" } },
        { "id": "invoices", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 200 }, "properties": { "connection": "Invoices", "tableName": "Invoices" } },
        { "id": "calc", "type": "flowchemy.calculate", "version": 1, "position": { "x": 300, "y": 0 }, "properties": {
            "matches": "sales.client = Invoices.client", "groupBy": "sales.client",
            "formulas": { "Sold": "sum(sales.amount)", "Billed": "sum(Invoices.amount)" } } }
        """,
        """
        { "from": "sales.table", "to": "calc.tables" },
        { "from": "invoices.table", "to": "calc.tables" }
        """);

    private static WorkflowDocument Workflow(string widgets, string links) => ProjectSerializer.Read($$"""
        {
          "format": "flowchemy.project",
          "formatVersion": 1,
          "name": "Demo",
          "workflows": [ { "id": "main", "name": "Main", "widgets": [ {{widgets}} ], "links": [ {{links}} ] } ]
        }
        """).Project!.Workflows[0];

    private static void CreateInvoicesDb(string path)
    {
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Invoices (id INTEGER PRIMARY KEY, client TEXT NOT NULL, amount NUMERIC, issued DATE, paid BOOLEAN);
                INSERT INTO Invoices VALUES (1, 'Acme', 120.50, '2026-01-05', 1);
                INSERT INTO Invoices VALUES (2, 'Acme', 80, '2026-02-10', 0);
                INSERT INTO Invoices VALUES (3, 'Globex', 200, '2026-03-01', 1);
                """;
            command.ExecuteNonQuery();
        }
    }

    private async Task CreateStoreAsync(string name, string folder, bool canAdd, IReadOnlyList<string>? fileTypes)
    {
        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto(name, null, DocumentStoreKind.Local, "Documents", folder, false, canAdd, fileTypes), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<List<RunEvent>> RunAsync(Guid projectId, WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
