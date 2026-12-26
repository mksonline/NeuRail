using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.TestKit;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Use case 1 (Iteration 9, demo step 5) through the real app: the project of <see cref="BonusDemo.DepartmentsProject"/>
/// over the demo's database and workbook gives the total bonus by department as a chart, a workbook and what the Hub's agent reads.
/// </summary>
public sealed class BonusDepartmentsDemoTests : IAsyncLifetime
{
    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public BonusDepartmentsDemoTests() => _factory = new NeuRailAppFactory { ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await BonusDemoSite.SeedAsync(_factory, BonusDemo.SamplePeople, Ct);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_TotalBonusByDepartment_GivesTheChartTheWorkbookAndChatTheTotals()
    {
        _model.ReplyWith("Management got the most: 42,438.");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Bonus by department");
        await NeuRailAppFactory.SetAgentsAsync(_client, projectId, BonusDemo.Agent());

        var events = await BonusDemoSite.RunAsync(_client, projectId, ProjectSerializer.Read(BonusDemo.Files()[BonusDemo.DepartmentsProjectFile]).Project!.Workflows[0], Ct);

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
}
