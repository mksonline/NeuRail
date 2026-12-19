using System.Text.Json;
using Bunit;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Replay from Executions (R3.4) and the terminal's timeline (R3.5).</summary>
public sealed class RunReplayTests : ClientTestContext
{
    private static readonly RunEvent[] Events =
    [
        new RunStarted("run-1", "main"),
        new WidgetStarted("load"),
        new WidgetSucceeded("load", [], 40),
        new IterationStarted("each", 0),
        new WidgetStarted("chat"),
        new TraceRaised("chat", TraceEntry.Create(TraceKind.Query, "Ran a query.", new Dictionary<string, string> { ["sql"] = "SELECT @p1" })),
        new TraceRaised("chat", TraceEntry.Create(TraceKind.Info, "Context pack.")),
        new RunPaused("chat", "before-query"),
        new RunResumed("chat", ResumeKind.Continue),
        new WidgetSucceeded("chat", [], 200),
        new IterationCompleted("each", 0, RunStatus.Succeeded),
        new WidgetSucceeded("each", [], 250),
        new WidgetSucceeded("cached", [], 0) { FromCache = true },
        new WidgetFailed("out", "boom", null),
        new RunCompleted(RunStatus.Failed, [], 500),
    ];

    [Fact]
    public void Replay_OfStoredEvents_MatchesTheLiveView()
    {
        var live = new RunMonitor(id => id);
        live.Start(null);
        foreach (var runEvent in Events)
        {
            live.Apply(runEvent);
        }

        var replay = new RunMonitor(id => id);
        replay.Show(Stored(Events));

        // Only the first line differs: "Run requested." live, "Stored run from …" in replay.
        Assert.Equal(Lines(live).Skip(1), Lines(replay).Skip(1));
        Assert.Equal(live.Timeline, replay.Timeline);
        Assert.Equal((RunStatus.Failed, false), (replay.Status!.Value, replay.TraceCapped));
    }

    [Fact]
    public void Timeline_ListsStepsInRunOrderWithItemsCacheAndFailures()
    {
        var monitor = new RunMonitor(id => id);
        monitor.Show(Stored(Events));

        Assert.Equal(
            [("load", (int?)null, 40L), ("chat", 0, 200L), ("each", null, 250L), ("cached", null, 0L)],
            monitor.Timeline.Where(entry => entry.Status == StepStatus.Succeeded).Select(entry => (entry.WidgetId, entry.Item, entry.ElapsedMilliseconds!.Value)));
        Assert.Equal("cached", RunTimeline.TimeText(monitor.Timeline[3]));
        Assert.Equal("failed", RunTimeline.TimeText(monitor.Timeline[4]));
    }

    [Fact]
    public void Replay_OfARunPastTheTraceCap_SaysSo()
    {
        RunEvent[] events =
        [
            new RunStarted("run-1", "main"),
            .. Enumerable.Range(0, TraceEntry.MaxPerRun + 1).Select(i => (RunEvent)new TraceRaised("chat", TraceEntry.Create(TraceKind.Step, $"Step {i}."))),
            new RunCompleted(RunStatus.Succeeded, [], 5),
        ];
        var monitor = new RunMonitor(id => id);
        monitor.Show(Stored(events));

        Assert.True(monitor.TraceCapped);
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, monitor.Console).Add(t => t.TraceCapped, true));
        Assert.Equal(LiveTerminal.CappedText, cut.Find("#trace-capped").TextContent.Trim());
        Assert.Contains("2,000", LiveTerminal.CappedText, StringComparison.Ordinal);
    }

    [Fact]
    public void Terminal_ShowsTheTimelineAsBarsScaledToTheLongestStep()
    {
        var monitor = new RunMonitor(id => id.ToUpperInvariant());
        monitor.Show(Stored(Events));

        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, monitor.Console).Add(t => t.Timeline, monitor.Timeline).Add(t => t.LabelOf, monitor.LabelOf));

        Assert.Empty(cut.FindAll("#trace-capped"));
        Assert.Contains("5 steps", cut.Find("#run-timeline summary").TextContent, StringComparison.Ordinal);
        var rows = cut.FindAll(".timeline-row");
        Assert.Equal(["LOAD", "CHAT (item 1)", "EACH", "CACHED", "OUT"], rows.Select(row => row.QuerySelector(".timeline-label")!.TextContent));
        Assert.Equal(["width: 16%", "width: 80%", "width: 100%", "width: 0", "width: 0"], rows.Select(row => row.QuerySelector(".timeline-bar")!.GetAttribute("style")));
        Assert.Contains("failed", rows[4].ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Terminal_WithoutSteps_HasNoTimeline()
    {
        var cut = Render<LiveTerminal>(p => p.Add(t => t.Lines, []));

        Assert.Empty(cut.FindAll("#run-timeline"));
    }

    // Stored runs reach the browser as JSON, so the events go through it as they would.
    private static RunDetailDto Stored(RunEvent[] events) => new(
        new RunSummaryDto(Guid.NewGuid(), Guid.NewGuid(), "Project", "main", RunStatus.Failed, null, new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc), 500, null),
        new Dictionary<string, string>(),
        JsonSerializer.Deserialize<List<RunEvent>>(JsonSerializer.Serialize<IReadOnlyList<RunEvent>>(events, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!);

    private static List<string> Lines(RunMonitor monitor) => [.. monitor.Console.Select(entry =>
        $"{entry.Kind}|{entry.Indent}|{entry.Level}|{entry.DeveloperOnly}|{entry.Text}|{string.Join(",", entry.Details ?? new Dictionary<string, string>())}")];
}
