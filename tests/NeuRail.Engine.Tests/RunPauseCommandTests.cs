using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Engine.Tests.SampleWidgets;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// Pause as a command on a run that runs (R8.16): the run waits at the next place it can, whether or not it stops at
/// breakpoints, and is then stepped and continued like one that reached a breakpoint. On a fake clock: no real waits.
/// </summary>
public sealed class RunPauseCommandTests
{
    private static readonly WidgetCatalog Catalog = new([typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget)]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // a → u → s: source, upper, sink; u has a breakpoint before it.
    private static WorkflowDocument Line() => Workflow(
        [Node("a", "test.source", new JsonObject { ["value"] = "hi" }), Node("u", "test.upper") with { Breakpoints = ["before"] }, Node("s", "test.sink")],
        ("a.text", "u.text"),
        ("u.upper", "s.text"));

    /// <summary>Runs the workflow, asks it to pause as soon as it has started, and answers each pause with <paramref name="answer"/>.</summary>
    private static async Task<List<string>> DriveAsync(RunControl control, Action<RunPaused, int> answer, EngineHarness? harness = null)
    {
        harness ??= new EngineHarness(catalog: Catalog);
        var events = new List<string>();
        var pauses = 0;
        await foreach (var runEvent in harness.Runner.RunAsync(Line(), EngineHarness.WorkspaceId, RunOptions.Default with { Control = control }, Token))
        {
            events.Add(EngineHarness.Describe(runEvent));
            switch (runEvent)
            {
                case RunStarted:
                    Assert.True(control.Pause());
                    break;
                case RunPaused paused:
                    Assert.Equal(paused, control.Paused);
                    answer(paused, pauses++);
                    break;
            }
        }

        return events;
    }

    private static RunControl Control(bool stopsAtBreakpoints) =>
        new(TimeProvider.System, TimeSpan.FromMinutes(15)) { StopsAtBreakpoints = stopsAtBreakpoints, AnswersQuestions = false };

    [Fact]
    public async Task Pause_ARunThatDoesNotStopAtBreakpoints_WaitsBeforeItsNextWidgetAndContinuePassesItsBreakpoints()
    {
        using var control = Control(stopsAtBreakpoints: false);

        var events = await DriveAsync(control, (_, _) => Assert.True(control.Continue()));

        Assert.Equal(
            [
                "run of main started",
                "paused at a before", "a resumed: Continue",
                "a started", "a succeeded: text=hi",
                "u started", "u succeeded: upper=HI",
                "s started", "s succeeded", "s published text \"Result\": HI",
                "run Succeeded",
            ],
            events);
        Assert.Null(control.Paused);
    }

    [Fact]
    public async Task Pause_NobodyComesBack_ThePauseLimitEndsTheRun()
    {
        // Security review M31: a run paused by command is ended by the pause limit like one at a breakpoint, so it
        // can't hold its place for ever.
        var harness = new EngineHarness(catalog: Catalog);
        using var control = new RunControl(harness.Time, TimeSpan.FromMinutes(15)) { StopsAtBreakpoints = false, AnswersQuestions = false };

        var events = await DriveAsync(control, (_, _) => harness.Time.Advance(TimeSpan.FromMinutes(15)), harness);

        Assert.Equal("run of main started", events[0]);
        Assert.Equal("paused at a before", events[1]);
        Assert.Contains(events, line => line.Contains("TimedOut", StringComparison.Ordinal));
        Assert.Equal("run Cancelled", events[^1]);
        Assert.DoesNotContain("s started", events);
    }

    [Fact]
    public async Task Pause_ThenStepOver_WaitsBeforeEachNextWidget()
    {
        using var control = Control(stopsAtBreakpoints: false);

        var events = await DriveAsync(control, (_, number) => Assert.True(number < 2 ? control.StepOver() : control.Continue()));

        Assert.Equal(
            ["paused at a before", "a resumed: StepOver", "paused at u before", "u resumed: StepOver", "paused at s before", "s resumed: Continue"],
            events.Where(line => line.Contains("paused", StringComparison.Ordinal) || line.Contains("resumed", StringComparison.Ordinal)));
        Assert.Equal("run Succeeded", events[^1]);
    }

    [Fact]
    public async Task Pause_ARunThatStopsAtBreakpoints_WaitsOnceMoreThanItsBreakpoints()
    {
        using var control = Control(stopsAtBreakpoints: true);

        var events = await DriveAsync(control, (_, _) => Assert.True(control.Continue()));

        Assert.Equal(
            ["paused at a before", "paused at u before"],
            events.Where(line => line.StartsWith("paused", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Pause_ARunThatAlreadyWaits_ReturnsFalseAndAsksForNothingMore()
    {
        using var control = Control(stopsAtBreakpoints: false);

        var events = await DriveAsync(control, (_, _) =>
        {
            Assert.False(control.Pause());
            Assert.True(control.Continue());
        });

        Assert.Single(events, line => line.StartsWith("paused", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pause_AndThenStop_EndsTheRunCancelled()
    {
        using var control = Control(stopsAtBreakpoints: false);

        var events = await DriveAsync(control, (_, _) => control.Stop());

        Assert.Equal(["run of main started", "paused at a before", "a resumed: Stop", "run Cancelled"], events);
        Assert.False(control.Pause());
    }

    [Fact]
    public void Pause_BeforeTheRunWaits_IsTakenOnceAndAskingAgainChangesNothing()
    {
        using var control = Control(stopsAtBreakpoints: false);

        Assert.True(control.Pause());
        Assert.True(control.Pause());
        Assert.True(control.ShouldPause("before", isSet: false));
        Assert.False(control.ShouldPause("before", isSet: false));
    }

    [Fact]
    public async Task Ask_ControlThatAnswersNoQuestions_HasNobodyToAsk()
    {
        // A run that has a control only so it can be paused and stopped holds no place among the runs that may wait
        // for a person: a widget that asks hears at once that nobody answers, as in a run without a control.
        using var control = Control(stopsAtBreakpoints: false);
        var asks = Workflow([Node("ask", "test.asking", new JsonObject { ["times"] = 1 })]);
        var events = new List<RunEvent>();

        await foreach (var runEvent in new EngineHarness().Runner.RunAsync(asks, EngineHarness.WorkspaceId, RunOptions.Default with { Control = control }, Token))
        {
            events.Add(runEvent);
        }

        Assert.Equal("NobodyToAsk", events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "ask").Outputs.Single().Text);
        Assert.DoesNotContain(events, runEvent => runEvent is ApprovalRequested or ApprovalAnswered);
    }
}
