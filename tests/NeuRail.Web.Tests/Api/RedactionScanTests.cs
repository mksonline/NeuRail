using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The redaction scan (plan M11.2d, demo step 15): a Confidential email and card number planted in a database never
/// leave it through any event, trace, preview, prompt, Peek, export, SARIF report or stored run. Chat answers across
/// two tables, joining only on the confirmed link. M12d (R3.6) adds a run that pauses at breakpoints and is stepped
/// over, into and on: its pause and resume events, previews, trace and replay stay masked too.
/// </summary>
public sealed class RedactionScanTests : IAsyncLifetime
{
    private const string Email = "ana.secret@example.com";
    private const string Card = "4111111111111111";

    private const string Ontology = """
        id: https://neurail.local/onto/sales
        name: Sales
        classes:
          Customer:
            description: One customer we bill.
            slots: [id, name, email, card]
            annotations: { neurail.source: Shop, neurail.table: Customers, neurail.status: confirmed }
          Contract:
            description: What a customer signed, with the month it renews.
            slots: [contract_id, holder, renews]
            annotations: { neurail.source: Shop, neurail.table: Contracts, neurail.status: confirmed }
          Invoice:
            slots: [invoice_id, customer, amount]
            annotations: { neurail.source: Shop, neurail.table: Invoices, neurail.status: confirmed }
        slots:
          id: { identifier: true, range: integer }
          name: {}
          email: {}
          card:
            annotations: { neurail.column: card_no }
          contract_id: { identifier: true, range: integer, annotations: { neurail.column: id } }
          renews: {}
          holder:
            range: Customer
            annotations: { neurail.column: customer_id, neurail.status: confirmed }
          invoice_id: { identifier: true, range: integer, annotations: { neurail.column: id } }
          amount: { range: decimal }
          customer:
            range: Customer
            annotations: { neurail.column: customer_id, neurail.status: confirmed }
        """;

    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public RedactionScanTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var data = Path.Join(_factory.DocumentsDirectory, "Data");
        Directory.CreateDirectory(data);
        CreateShopDb(Path.Join(data, "shop.db"));
        var store = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Data", null, DocumentStoreKind.Local, "Documents", "Data", false, false, [".db"]), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Echo"), Ct)).StatusCode);
        var database = new CredentialInputDto(
            "Shop", "database", new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = "$store:Data", ["path"] = "shop.db" }, new Dictionary<string, string?>());
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/credentials", database, Ct)).StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Demo_ChatAcrossTwoTables_NoConfidentialValueLeavesTheDatabase()
    {
        var created = await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Ontology.ReplaceLineEndings("\n")), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ontology = (await created.Content.ReadFromJsonAsync<OntologyDto>(Ct))!;
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "March renewals");

        var events = await RunAsync(projectId, Workflow);

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Contains(events.OfType<WidgetSucceeded>(), step => step.WidgetId == "customers");

        // Chat read the three things the question touches, joining only on the confirmed links, under the ontology.
        var traces = events.OfType<TraceRaised>().Where(trace => trace.WidgetId == "chat").ToList();
        Assert.Contains(traces, trace => trace.Entry.Message.Contains("joins only on Contract.holder → Customer, Invoice.customer → Customer", StringComparison.Ordinal));
        Assert.Equal(3, traces.Count(trace => trace.Entry.Kind == Core.Widgets.TraceKind.Query));
        var prompt = string.Join("\n", _model.Sent.Single().Select(message => message.Text));
        Assert.Contains("<data thing=\"Contract\">", prompt, StringComparison.Ordinal);
        Assert.Contains("| 2026-03 |", prompt, StringComparison.Ordinal);
        Assert.Contains("Match rows of two tables only as the links below say", prompt, StringComparison.Ordinal);

        // The scan: every place a value could surface.
        var surfaces = new List<(string Where, string Text)>
        {
            ("events", string.Join("\n", events.Select(each => JsonSerializer.Serialize(each, JsonSerializerOptions.Web)))),
            ("prompt", prompt),
        };
        var run = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
        surfaces.Add(("stored run", await _client.GetStringAsync($"api/v1/runs/{run.Id}", Ct)));
        var peek = await _client.PostAsJsonAsync($"api/v1/ontologies/{ontology.Id}/peek", new OntologySampleDto(ontology.Document, OntologyFormat.Yaml, "Customer"), Ct);
        Assert.Equal(HttpStatusCode.OK, peek.StatusCode);
        surfaces.Add(("peek", await peek.Content.ReadAsStringAsync(Ct)));
        surfaces.Add(("export", await _client.GetStringAsync($"api/v1/ontologies/{ontology.Id}/export?format=json", Ct)));
        surfaces.Add(("sarif", await _client.GetStringAsync($"api/v1/ontologies/{ontology.Id}/check-report", Ct)));
        surfaces.Add(("check json", await _client.GetStringAsync($"api/v1/ontologies/{ontology.Id}/check-report?format=json", Ct)));
        foreach (var (where, text) in surfaces)
        {
            Assert.False(text.Contains(Email, StringComparison.OrdinalIgnoreCase), $"The email leaked through the {where}.");
            Assert.False(text.Contains(Card, StringComparison.Ordinal), $"The card number leaked through the {where}.");
        }

        Assert.Contains("Ana", surfaces[0].Text, StringComparison.Ordinal);
        Assert.Contains("••••", surfaces[3].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PausedAndSteppedRun_NoConfidentialValueInAnyEventPreviewOrReplay()
    {
        await _client.PostAsJsonAsync("api/v1/ontologies", new OntologyInputDto("Sales", null, OntologyFormat.Yaml, Ontology.ReplaceLineEndings("\n")), Ct);
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Stepped");
        var workflow = Workflow with
        {
            Widgets = [.. Workflow.Widgets.Select(widget => widget.Id is "shown" or "chat" ? widget with { Breakpoints = ["before"] } : widget)],
        };
        string[] commands = ["step-into", "step", "continue", "continue"];

        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/v1/projects/{projectId}/workflows/main/runs")
        {
            Content = JsonContent.Create(new RunRequestDto(workflow, UseCache: false, StopAtBreakpoints: true)),
        };
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var lines = new List<string>();
        var events = new List<RunEvent>();
        string? runId = null;
        var next = 0;
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            lines.Add(data);
            var runEvent = JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!;
            events.Add(runEvent);
            runId ??= (runEvent as RunStarted)?.RunId;
            if (runEvent is RunPaused)
            {
                var command = commands[Math.Min(next++, commands.Length - 1)];
                Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{runId}/{command}", null, Ct)).StatusCode);
            }
        }

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.True(events.OfType<RunPaused>().Count() >= 2, "The run paused at both breakpoints.");
        Assert.Contains(events.OfType<RunResumed>(), resumed => resumed.How == ResumeKind.StepInto);
        Assert.NotEmpty(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "customers").Outputs);

        var run = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items[0];
        var surfaces = new List<(string Where, string Text)>
        {
            ("stream", string.Join("\n", lines)),
            ("prompt", string.Join("\n", _model.Sent.SelectMany(messages => messages).Select(message => message.Text))),
            ("replay", await _client.GetStringAsync($"api/v1/runs/{run.Id}", Ct)),
        };
        surfaces.AddRange(events.Select(each => (each.GetType().Name, JsonSerializer.Serialize(each, JsonSerializerOptions.Web))));
        foreach (var (where, text) in surfaces)
        {
            Assert.False(text.Contains(Email, StringComparison.OrdinalIgnoreCase), $"The email leaked through the {where}.");
            Assert.False(text.Contains(Card, StringComparison.Ordinal), $"The card number leaked through the {where}.");
        }

        Assert.Contains("••••", surfaces[2].Text, StringComparison.Ordinal);
        Assert.Contains("Ana", surfaces[0].Text, StringComparison.Ordinal);
    }

    private static WorkflowDocument Workflow { get; } = ProjectSerializer.Read("""
        {
          "format": "flowchemy.project",
          "formatVersion": 1,
          "name": "Demo",
          "workflows": [ { "id": "main", "name": "Main", "widgets": [
            { "id": "customers", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 0 }, "properties": { "connection": "Shop", "tableName": "Customers", "ontology": "$onto:Sales" } },
            { "id": "contracts", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 200 }, "properties": { "connection": "Shop", "tableName": "Contracts", "ontology": "$onto:Sales" } },
            { "id": "invoices", "type": "flowchemy.data-table", "version": 1, "position": { "x": 0, "y": 400 }, "properties": { "connection": "Shop", "tableName": "Invoices", "ontology": "$onto:Sales" } },
            { "id": "shown", "type": "flowchemy.brief", "version": 2, "position": { "x": 300, "y": 0 }, "properties": { "brief": "{input}" }, "result": { "name": "Customers" } },
            { "id": "question", "type": "flowchemy.text-input", "version": 1, "position": { "x": 0, "y": 600 }, "properties": { "value": "Total invoiced for customers whose contract renews in March?" } },
            { "id": "chat", "type": "flowchemy.chat", "version": 1, "position": { "x": 300, "y": 300 }, "properties": { "credential": "Echo", "model": "echo" } }
          ], "links": [
            { "from": "customers.table", "to": "shown.input" },
            { "from": "customers.source", "to": "chat.tables" },
            { "from": "contracts.source", "to": "chat.tables" },
            { "from": "invoices.source", "to": "chat.tables" },
            { "from": "question.text", "to": "chat.question" }
          ] } ]
        }
        """).Project!.Workflows[0];

    private static void CreateShopDb(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE Customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, email TEXT, card_no TEXT);
            CREATE TABLE Contracts (id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL, renews TEXT);
            CREATE TABLE Invoices (id INTEGER PRIMARY KEY, customer_id INTEGER NOT NULL, amount NUMERIC);
            INSERT INTO Customers VALUES (1, 'Ana', '{Email}', '{Card}');
            INSERT INTO Customers VALUES (2, 'Bo', 'bo@example.com', '5500000000000004');
            INSERT INTO Contracts VALUES (1, 1, '2026-03');
            INSERT INTO Contracts VALUES (2, 2, '2026-07');
            INSERT INTO Invoices VALUES (1, 1, 120.50);
            INSERT INTO Invoices VALUES (2, 1, 80);
            INSERT INTO Invoices VALUES (3, 2, 200);
            """;
        command.ExecuteNonQuery();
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
