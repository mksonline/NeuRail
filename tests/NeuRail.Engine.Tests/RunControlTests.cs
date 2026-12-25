using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.Widgets.Flow;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Pause and step at breakpoints (R3.1, DEC-081), on a fake clock: no real waits.</summary>
public sealed class RunControlTests
{
    private static readonly WidgetCatalog Catalog = new(
    [
        typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget), typeof(TracingWidget), typeof(ForEachWidget),
    ]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WidgetNode Source(string id, string value = "hi") => Node(id, "test.source", new JsonObject { ["value"] = value });

    private static WidgetNode At(WidgetNode node, params string[] breakpoints) => node with { Breakpoints = breakpoints };

    // a → u → s: source, upper, sink.
    private static WorkflowDocument Line(WidgetNode? a = null, WidgetNode? u = null, WidgetNode? s = null) => Workflow(
        [a ?? Source("a"), u ?? Node("u", "test.upper"), s ?? Node("s", "test.sink")],
        ("a.text", "u.text"),
        ("u.upper", "s.text"));

    // t → s: a widget with the checkpoint "before-call", then a sink.
    private static WorkflowDocument Traced(params string[] breakpoints) => Workflow(
        [At(Node("t", "test.tracing"), breakpoints), Node("s", "test.sink")],
        ("t.text", "s.text"));

    private static (EngineHarness Harness, RunControl Control) Create(EngineOptions? options = null)
    {
        var harness = new EngineHarness(options, Catalog);
        return (harness, new RunControl(harness.Time, TimeSpan.FromMinutes(15)));
    }

    /// <summary>Runs the workflow and answers each pause with <paramref name="answer"/>, given the pause and its number from 0.</summary>
    private static async Task<List<RunEvent>> DriveAsync(
        EngineHarness harness, WorkflowDocument workflow, RunControl control, Action<RunPaused, int> answer, RunOptions? options = null, CancellationToken? cancellationToken = null)
    {
        var events = new List<RunEvent>();
        var pauses = 0;
        await foreach (var runEvent in harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, (options ?? RunOptions.Default) with { Control = control }, cancellationToken ?? Token))
        {
            events.Add(runEvent);
            if (runEvent is RunPaused paused)
            {
                Assert.Equal(paused, control.Paused);
                answer(paused, pauses++);
            }
        }

        return events;
    }

    private static List<string> Describe(List<RunEvent> events) => [.. events.Select(EngineHarness.Describe)];

    [Fact]
    public async Task RunAsync_BreakpointBeforeAWidget_PausesBeforeItStarts()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Line(u: At(Node("u", "test.upper"), "before")), control, (_, _) => Assert.True(control.Continue()));

        Assert.Equal(
            [
                "run of main started",
                "a started", "a succeeded: text=hi",
                "paused at u before", "u resumed: Continue",
                "u started", "u succeeded: upper=HI",
                "s started", "s succeeded", "s published text \"Result\": HI",
                "run Succeeded",
            ],
            Describe(events));
        Assert.Null(control.Paused);
    }

    [Fact]
    public async Task RunAsync_StepInto_StopsAtTheWidgetsNextCheckpoint()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Traced("before"), control, (_, number) => Assert.True(number == 0 ? control.StepInto() : control.Continue()));

        Assert.Equal(
            [
                "run of main started",
                "paused at t before", "t resumed: StepInto",
                "t started",
                "paused at t before-call", "t resumed: Continue",
                "t trace Step: Step 0 with .",
                "t succeeded: text=done",
                "s started", "s succeeded", "s published text \"Result\": done",
                "run Succeeded",
            ],
            Describe(events));
    }

    [Fact]
    public async Task RunAsync_StepOver_RunsTheWidgetAndStopsBeforeTheNext()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Line(a: At(Source("a"), "before")), control, (_, number) => Assert.True(number < 2 ? control.StepOver() : control.Continue()));

        Assert.Equal(
            ["paused at a before", "paused at u before", "paused at s before"],
            events.OfType<RunPaused>().Select(EngineHarness.Describe));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_StepOverAWidgetWithACheckpointBreakpoint_StopsInsideIt()
    {
        var (harness, control) = Create();
        var workflow = Workflow([At(Source("a"), "before"), At(Node("t", "test.tracing"), "before-call")]);

        var events = await DriveAsync(harness, workflow, control, (_, number) => Assert.True(number == 0 ? control.StepOver() : control.Continue()));

        Assert.Equal(
            ["paused at a before", "paused at t before", "paused at t before-call"],
            events.OfType<RunPaused>().Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_Continue_RunsToTheNextBreakpointOnly()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Line(a: At(Source("a"), "before"), s: At(Node("s", "test.sink"), "before")), control, (_, _) => control.Continue());

        Assert.Equal(["paused at a before", "paused at s before"], events.OfType<RunPaused>().Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_Stop_EndsTheRunCancelled()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Line(u: At(Node("u", "test.upper"), "before")), control, (_, _) => control.Stop());

        Assert.Equal(
            ["run of main started", "a started", "a succeeded: text=hi", "paused at u before", "u resumed: Stop", "run Cancelled"],
            Describe(events));
        Assert.True(control.Stopping.IsCancellationRequested);
        Assert.False(control.TimedOut);
    }

    [Fact]
    public async Task RunAsync_StopAtACheckpoint_EndsTheRunCancelled()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Traced("before-call"), control, (_, _) => control.Stop());

        Assert.Equal(
            ["run of main started", "t started", "paused at t before-call", "t resumed: Stop", "run Cancelled"],
            Describe(events));
    }

    [Fact]
    public async Task RunAsync_PauseLongerThanTheLimit_StopsTheRunWithAMessage()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Line(u: At(Node("u", "test.upper"), "before")), control, (_, _) => harness.Time.Advance(TimeSpan.FromMinutes(15)));

        Assert.Equal(
            [
                "run of main started", "a started", "a succeeded: text=hi",
                "paused at u before", "u resumed: TimedOut",
                "u failed: The run waited at a breakpoint for 15 minutes and was stopped.",
                "run Cancelled",
            ],
            Describe(events));
        Assert.True(control.TimedOut);

        // DEC-118: the pause limit isn't the step's time limit, so it reads as a plain widget failure.
        Assert.Equal(IssueCodes.WidgetFailure, Assert.Single(events.OfType<WidgetFailed>()).Code);
    }

    [Fact]
    public async Task RunAsync_PauseLimitAtACheckpoint_StopsTheRunWithAMessage()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Traced("before-call"), control, (_, _) => harness.Time.Advance(TimeSpan.FromMinutes(15)));

        Assert.Equal(
            [
                "run of main started", "t started", "paused at t before-call", "t resumed: TimedOut",
                "t failed: The run waited at a breakpoint for 15 minutes and was stopped.",
                "run Cancelled",
            ],
            Describe(events));
    }

    [Fact]
    public async Task RunAsync_PausedAtACheckpoint_TheWidgetTimeoutDoesNotRun()
    {
        var (harness, control) = Create(new EngineOptions { WidgetTimeoutSeconds = 5 });

        var events = await DriveAsync(harness, Traced("before-call"), control, (_, _) =>
        {
            harness.Time.Advance(TimeSpan.FromMinutes(10));
            control.Continue();
        });

        var succeeded = events.OfType<WidgetSucceeded>().First(step => step.WidgetId == "t");
        Assert.Equal(0, succeeded.ElapsedMilliseconds);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_WidgetWithABreakpointAndAControl_SkipsTheStepCache()
    {
        var (harness, control) = Create();
        await harness.RunAsync(Line(), Token);

        var events = await DriveAsync(harness, Line(u: At(Node("u", "test.upper"), "before")), control, (_, _) => control.Continue());

        Assert.True(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "a").FromCache);
        Assert.False(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "u").FromCache);
    }

    [Fact]
    public async Task RunAsync_SteppingIntoACachedWidget_RunsIt()
    {
        var (harness, control) = Create();
        await harness.RunAsync(Line(), Token);

        var events = await DriveAsync(harness, Line(a: At(Source("a"), "before")), control, (_, number) => Assert.True(number == 0 ? control.StepInto() : control.Continue()));

        Assert.False(events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "a").FromCache);
    }

    [Fact]
    public async Task RunAsync_BreakpointsWithoutAControl_DoNotPause()
    {
        var harness = new EngineHarness(catalog: Catalog);

        var events = await harness.RunAsync(Line(u: At(Node("u", "test.upper"), "before")), Token);

        Assert.DoesNotContain(events, runEvent => runEvent is RunPaused or RunResumed);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_PageClosedWhilePaused_EndsTheRunCancelled()
    {
        var (harness, control) = Create();
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var events = await DriveAsync(harness, Line(u: At(Node("u", "test.upper"), "before")), control, (_, _) => closing.Cancel(), cancellationToken: closing.Token);

        Assert.Equal(["paused at u before", "run Cancelled"], events.Skip(3).Select(EngineHarness.Describe));
    }

    [Fact]
    public void Commands_WhenTheRunIsNotPaused_ReturnFalse()
    {
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));

        Assert.False(control.StepOver());
        Assert.False(control.StepInto());
        Assert.False(control.Continue());
        Assert.Null(control.Paused);
    }

    [Fact]
    public void Constructor_PauseLimitNotPositive_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RunControl(TimeProvider.System, TimeSpan.Zero));

    private static WorkflowDocument Loop(WidgetNode owner, WidgetNode member) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [Source("list", "a\nb"), owner, member, Node("s", "test.sink")],
        Links = [new Link("list.text", "each.list"), new Link("each.item", "m.text"), new Link("m.upper", "each.result"), new Link("each.results", "s.text")],
        Frames = [new Frame { Id = "f", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(300, 200), Widgets = ["m"] }],
    };

    [Fact]
    public async Task RunAsync_BreakpointInsideAForEach_PausesInEachItem()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Loop(Node("each", ForEachWidget.TypeId), At(Node("m", "test.upper"), "before")), control, (_, _) => control.Continue());

        Assert.Equal(["paused at m before item 0", "paused at m before item 1"], events.OfType<RunPaused>().Select(EngineHarness.Describe));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_BreakpointOnAForEach_PausesOnceBeforeItsItems()
    {
        var (harness, control) = Create();

        var events = await DriveAsync(harness, Loop(At(Node("each", ForEachWidget.TypeId), "before"), Node("m", "test.upper")), control, (_, _) => control.Continue());

        var described = Describe(events);
        Assert.Single(events.OfType<RunPaused>());
        Assert.True(described.IndexOf("paused at each before") < described.IndexOf("each started"));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task RunAsync_TraceBeforeACheckpoint_ArrivesWhileTheWidgetWaits()
    {
        var (harness, control) = Create();
        var workflow = Workflow([At(Node("t", "test.tracing", new JsonObject { ["traceFirst"] = true }), "before-call")]);

        var events = await DriveAsync(harness, workflow, control, (_, _) => control.Continue());

        Assert.Equal(
            ["run of main started", "t started", "t trace Step: Step 0 with .", "paused at t before-call", "t resumed: Continue", "t succeeded: text=done", "t published text \"\": done", "run Succeeded"],
            Describe(events));
    }
}
