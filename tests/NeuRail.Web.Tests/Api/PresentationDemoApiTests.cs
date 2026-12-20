using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit.Media;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Iteration 3 demo through the real app with the steering example (M13.1a part): Presentation reads the storyboard and
/// both workbooks from a store folder, resolves each slide's table and shows its guesses as warnings; a misspelled
/// column and OPEN ITEMS stop the run.
/// </summary>
public sealed class PresentationDemoApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        var folder = Path.Join(_factory.DocumentsDirectory, "Steering", "Q3");
        Directory.CreateDirectory(folder);
        foreach (var (name, bytes) in SteeringFixture.Files())
        {
            await File.WriteAllBytesAsync(Path.Join(folder, name), bytes, Ct);
        }

        var response = await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Steering", null, DocumentStoreKind.Local, "Documents", "Steering", true, true, null), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_SteeringStoryboard_ResolvesTheSlideTablesWithWarnings()
    {
        var started = TimeProvider.System.GetTimestamp();

        var events = await RunAsync("storyboard.txt");

        Assert.Empty(events.OfType<WidgetFailed>());
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var issues = events.OfType<IssueRaised>().Select(raised => raised.Issue).ToList();
        Assert.Contains(issues, issue => issue.Code == IssueCodes.ColumnFuzzy && issue.Message.Contains("used \"Region Name\" for \"Region\"", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.Code == IssueCodes.TotalsExcluded && issue.Message.Contains("Grand total", StringComparison.Ordinal));
        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
        var summary = Assert.Single(events.OfType<ResultPublished>(), published => published.WidgetId == "deck");
        Assert.Equal("Storyboard: 10 slides", summary.Title);
        var text = ((JsonElement)summary.Value!).GetString()!;
        Assert.Contains("- Slide 3 – Revenue vs target: 56 rows × 3 columns", text, StringComparison.Ordinal); // one per order row; charts group them in M13.1b
        Assert.Contains("- Slide 6 – Spend vs budget: 4 rows × 4 columns", text, StringComparison.Ordinal); // Budget and Sales aggregated to the quarter, then joined
        TestContext.Current.SendDiagnosticMessage($"Presentation M13.1a demo run: {TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task Run_MisspelledColumn_StopsListingTheRealHeaders()
    {
        await WriteStoryboardAsync("wrong.txt", SteeringFixture.Storyboard.Replace("Revenue › Actual, Revenue › Target", "Revenue › Actul, Revenue › Target", StringComparison.Ordinal));

        var events = await RunAsync("wrong.txt");

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Contains("no column \"Revenue › Actul\"", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Columns found: Quarter, Region Name, Channel, Orders, Revenue › Actual, Revenue › Target, Margin %", failed.Message, StringComparison.Ordinal);
        Assert.Contains("Did you mean \"Revenue › Actual\"?", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_OpenItems_StopsTheRun()
    {
        await WriteStoryboardAsync("open.txt", SteeringFixture.Storyboard + "\nOPEN ITEMS\n- Confirm the Q4 forecast with finance\n");

        var events = await RunAsync("open.txt");

        Assert.Contains("OPEN ITEMS", Assert.Single(events.OfType<WidgetFailed>()).Message, StringComparison.Ordinal);
        Assert.Contains(events.OfType<IssueRaised>(), raised => raised.Issue.Code == IssueCodes.StoryboardOpenItems);
    }

    private Task WriteStoryboardAsync(string name, string text) =>
        File.WriteAllTextAsync(Path.Join(_factory.DocumentsDirectory, "Steering", "Q3", name), text, Ct);

    private async Task<List<RunEvent>> RunAsync(string storyboard)
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Steering deck");
        var workflow = ProjectSerializer.Read($$"""
            {
              "format": "flowchemy.project",
              "formatVersion": 1,
              "name": "Demo",
              "workflows": [ { "id": "main", "name": "Main", "widgets": [
                { "id": "deck", "type": "flowchemy.presentation", "version": 1, "position": { "x": 0, "y": 0 }, "properties": {
                    "store": "$store:Steering", "folder": "Q3", "storyboard": "{{storyboard}}", "saveAs": "Decks/steering-q3.pptx" } }
              ], "links": [] } ]
            }
            """).Project!.Workflows[0];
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
