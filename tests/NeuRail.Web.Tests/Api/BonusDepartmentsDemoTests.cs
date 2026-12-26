using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Ontology;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Spreadsheets;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.Data.Sqlite;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Use case 1 (Iteration 9, demo step 5) through the real app: the project of <see cref="BonusDemo.DepartmentsProject"/>
/// over the demo's database and workbook gives the total bonus by department as a chart, a workbook and what Chat reads.
/// </summary>
public sealed class BonusDepartmentsDemoTests : IAsyncLifetime
{
    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public BonusDepartmentsDemoTests() => _factory = new NeuRailAppFactory { ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "bonus");
        Directory.CreateDirectory(folder);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Join(folder, BonusDemo.DatabaseFile), Pooling = false }.ToString()))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = BonusDemo.CreateSql();
            await command.ExecuteNonQueryAsync(Ct);
        }

        await using (var workbook = File.Create(Path.Join(folder, BonusDemo.WorkbookFile)))
        {
            await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([BonusDemo.Bonuses()], workbook, Ct);
        }

        // What the folder's README asks for once.
        await CreatedAsync("document-stores", new DocumentStoreInputDto(BonusDemo.StoreName, null, DocumentStoreKind.Local, "Documents", "bonus", false, false, [".db", ".xlsx"]));
        await CreatedAsync("assistants", AssistantSeeds.Echo(BonusDemo.ModelAssistant));
        await CreatedAsync("credentials", new CredentialInputDto(
            BonusDemo.DatabaseCredential,
            "database",
            new Dictionary<string, string?> { ["engine"] = "sqlite", ["store"] = $"$store:{BonusDemo.StoreName}", ["path"] = BonusDemo.DatabaseFile },
            new Dictionary<string, string?>()));
        await CreatedAsync("ontologies", new OntologyInputDto(BonusDemo.OntologyName, null, OntologyFormat.Yaml, BonusDemo.Ontology));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_TotalBonusByDepartment_GivesTheChartTheWorkbookAndChatTheTotals()
    {
        _model.ReplyWith("Management got the most: 42,438.");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Bonus by department");
        await NeuRailAppFactory.SetAgentsAsync(_client, projectId, BonusDemo.Agent());

        var events = await RunAsync(projectId, ProjectSerializer.Read(BonusDemo.Files()[BonusDemo.DepartmentsProjectFile]).Project!.Workflows[0]);

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var results = events.OfType<ResultPublished>().ToDictionary(published => published.WidgetId);
        var spec = ((JsonElement)results["chart"].Value!).GetProperty("spec");
        var totals = spec.GetProperty("labels").EnumerateArray().Select(label => label.GetString())
            .Zip(spec.GetProperty("series")[0].GetProperty("values").EnumerateArray().Select(value => value.GetDecimal())).Order();
        Assert.Equal([("Analytics", 10306m), ("Engineering", 30628m), ("Management", 42438m)], totals);
        Assert.Contains("bonus-by-department.xlsx", JsonSerializer.Serialize(results["workbook"].Value), StringComparison.Ordinal);
        Assert.Contains("42,438", JsonSerializer.Serialize(results["chat"].Value), StringComparison.Ordinal);

        // Chat reads the sums Calculate made, and no person's row.
        var sent = string.Join('\n', Assert.Single(_model.Sent).Select(message => message.Text));
        Assert.Contains("42438", sent.Replace(",", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("Rossi", sent, StringComparison.Ordinal);
    }

    private async Task CreatedAsync<T>(string what, T body) =>
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync($"api/v1/{what}", body, Ct)).StatusCode);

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
