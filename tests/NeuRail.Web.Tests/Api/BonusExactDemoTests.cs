using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.TestKit;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Use case 1, whole (Iteration 10, demo step 5) through the real app: over 5,000 people, the Hub without an agent of
/// <see cref="BonusDemo.ExactProject"/> joins the tables, Calculate keeps 2026 and adds up, and the chart and the
/// workbook have the exact totals with no model asked.
/// </summary>
public sealed class BonusExactDemoTests : IAsyncLifetime
{
    private readonly EchoChatClientProvider _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    public BonusExactDemoTests() => _factory = new NeuRailAppFactory { ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await BonusDemoSite.SeedAsync(_factory, BonusDemo.ManyPeople, Ct);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_FiveThousandPeople_GivesTheExactTotalsOf2026AndAsksNoModel()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Bonus, exact");
        await NeuRailAppFactory.SetAgentsAsync(_client, projectId, BonusDemo.Agent());

        var events = await BonusDemoSite.RunAsync(_client, projectId, ProjectSerializer.Read(BonusDemo.Files()[BonusDemo.ExactProjectFile]).Project!.Workflows[0], Ct);

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var results = events.OfType<ResultPublished>().ToDictionary(published => published.WidgetId);
        var spec = ((JsonElement)results["chart"].Value!).GetProperty("spec");
        var totals = spec.GetProperty("labels").EnumerateArray().Select(label => label.GetString()!)
            .Zip(spec.GetProperty("series")[0].GetProperty("values").EnumerateArray().Select(value => value.GetDecimal())).Order();

        // Eight departments, every bonus of 2026 counted once: the sums the demo's data comes to, worked out apart from the join.
        var expected = BonusDemo.Totals(BonusDemo.ManyPeople, 2026);
        Assert.Equal(8, expected.Count);
        Assert.Equal(expected.Select(total => (total.Key, total.Value)).Order(), totals);
        Assert.Contains("bonus-2026-by-department.xlsx", JsonSerializer.Serialize(results["workbook"].Value), StringComparison.Ordinal);

        // The Hub with the agent only passes on what is linked, and the Conversation has no question: nobody asks a model.
        Assert.Empty(_model.Sent);
    }
}
