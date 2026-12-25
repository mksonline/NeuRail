using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.Widgets.Flow;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Repeat frames (R3.2): rounds until the owner stops, <c>round</c> in references; and run modes (R3.20, DEC-089).</summary>
public sealed class RepeatAndModeTests
{
    private static readonly WidgetCatalog RepeatCatalog = new(
    [
        typeof(SourceWidget), typeof(UpperWidget), typeof(SinkWidget), typeof(RepeatUntilWidget), typeof(ModeWidget),
    ]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static EngineHarness Harness(EngineOptions? options = null) => new(options, RepeatCatalog);

    // start → repeat; inside the frame a source writes "{{round}}: {{item}}"; repeat.final → sink.
    private static WorkflowDocument Repeat(string condition, int maxRounds = 3) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("start", "test.source", new JsonObject { ["value"] = "draft" }),
            Node("rep", RepeatUntilWidget.TypeId, new JsonObject { ["condition"] = condition, ["maxRounds"] = maxRounds }),
            Node("m", "test.source", new JsonObject { ["value"] = "{{round}}: {{item}}" }),
            Node("s", "test.sink"),
        ],
        Links = [new Link("start.text", "rep.input"), new Link("m.text", "rep.result"), new Link("rep.final", "s.text")],
        Frames = [new Frame { Id = "f", Owner = "rep", Position = new Position(0, 0), Size = new CanvasSize(300, 200), Widgets = ["m"] }],
    };

    [Fact]
    public async Task Repeat_ConditionMetOnRoundTwo_RunsTwoRoundsAndReturnsTheLast()
    {
        var events = await Harness().RunAsync(Repeat("round >= 2"), Token);

        var described = events.Select(EngineHarness.Describe).ToList();
        Assert.Equal(2, events.OfType<IterationStarted>().Count());
        Assert.Contains("m succeeded: text=1: draft", described);
        Assert.Contains("m succeeded: text=2: 1: draft", described);
        Assert.Contains("s published text \"Result\": 2: 1: draft", described);
        Assert.Contains(described, line => line.StartsWith("rep trace Decision: ↺ Round 2 of 3", StringComparison.Ordinal));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Repeat_ConditionGivesNoTrueOrFalse_TheFailureNamesTheCondition()
    {
        // R7.12, DEC-157: only a run finds this, and a click on the failure opens the condition.
        var events = await Harness().RunAsync(Repeat("len(result)"), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal(("rep", "condition"), (failed.WidgetId, failed.Property));
        Assert.Contains("didn't give true or false", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Repeat_NeverMet_StopsAtMaxRoundsWithAWarning()
    {
        var events = await Harness().RunAsync(Repeat("false", maxRounds: 2), Token);

        Assert.Equal(2, events.OfType<IterationStarted>().Count());
        Assert.Contains("rep " + IssueCodes.RoundsUsedUp, events.Select(EngineHarness.Describe));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Repeat_InADraft_RunsOneRound()
    {
        var events = await Harness().RunAsync(Repeat("false"), new RunOptions { Mode = RunMode.Draft, Sample = SampleOptions.Default }, Token);

        var started = Assert.IsType<RunStarted>(events[0]);
        Assert.Equal((RunMode.Draft, 20), (started.Mode, started.Sample!.Share));
        Assert.Single(events.OfType<IterationStarted>());
        Assert.Contains("s published text \"Result\": 1: draft", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task Repeat_ExpressionFails_FailsTheOwner()
    {
        var events = await Harness().RunAsync(Repeat("len(result)"), Token);

        Assert.Contains(events, runEvent => runEvent is WidgetFailed { WidgetId: "rep" } failed && failed.Message.Contains("true or false", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Mode_WidgetsSeeIt_AndADraftNeverReusesAFinalsCache()
    {
        var workflow = Workflow([Node("m", "test.mode"), Node("s", "test.sink")], ("m.text", "s.text"));
        var harness = Harness();

        var final = await harness.RunAsync(workflow, new RunOptions { UseCache = true }, Token);
        var draft = await harness.RunAsync(workflow, new RunOptions { UseCache = true, Mode = RunMode.Draft }, Token);
        var again = await harness.RunAsync(workflow, new RunOptions { UseCache = true, Mode = RunMode.Draft }, Token);

        Assert.Contains("m succeeded: text=Final", final.Select(EngineHarness.Describe));
        Assert.Contains("m succeeded: text=Draft", draft.Select(EngineHarness.Describe));
        Assert.Contains("m succeeded from cache: text=Draft", again.Select(EngineHarness.Describe));
    }

    [Theory]
    [InlineData(RunSource.Editor, RunMode.Draft, RunMode.Draft, true)]
    [InlineData(RunSource.Editor, RunMode.PlanPreview, RunMode.PlanPreview, true)]
    [InlineData(RunSource.Editor, RunMode.Final, RunMode.Final, false)]
    [InlineData(RunSource.Schedule, RunMode.Draft, RunMode.Final, false)]
    [InlineData(RunSource.Trigger, RunMode.Draft, RunMode.Final, false)]
    [InlineData(RunSource.Api, RunMode.PlanPreview, RunMode.Final, false)]
    [InlineData(RunSource.Template, RunMode.Draft, RunMode.Final, false)]
    [InlineData(RunSource.Nested, RunMode.Draft, RunMode.Final, false)]
    public void For_Source_IsFinalWhereNobodyWatches(RunSource source, RunMode requested, RunMode mode, bool sampled)
    {
        var (actual, sample) = RunModes.For(source, requested, null);

        Assert.Equal(mode, actual);
        Assert.Equal(sampled, sample is not null);
    }

    [Fact]
    public void For_EditorDraftWithASample_KeepsIt()
    {
        var chosen = new SampleOptions(50, SampleStrategy.Spread);

        Assert.Same(chosen, RunModes.For(RunSource.Editor, RunMode.Draft, chosen).Sample);
    }
}
