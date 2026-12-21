using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary><i>Why did this run?</i> (DEC-091): each step says why it ran or was reused, and Run to here.</summary>
public sealed class StepWhyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WidgetNode Source(string id, string value) => Node(id, "test.source", new JsonObject { ["value"] = value });

    private static WorkflowDocument Chain(string value) =>
        Workflow([Source("a", value), Node("u", "test.upper"), Node("s", "test.sink")], ("a.text", "u.text"), ("u.upper", "s.text"));

    private static StepWhy WhyOf(List<RunEvent> events, string widgetId) =>
        events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == widgetId).Why!;

    [Fact]
    public async Task RunAsync_FirstRun_SaysNoEarlierRun()
    {
        var events = await new EngineHarness().RunAsync(Chain("Hello"), Token);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.Equal(StepWhyKind.NoEarlierRun, step.Why!.Kind));
    }

    [Fact]
    public async Task RunAsync_NothingChanged_SaysCacheHit()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Hello"), Token);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.Equal((StepWhyKind.CacheHit, true), (step.Why!.Kind, step.FromCache)));
    }

    [Fact]
    public async Task RunAsync_ChangedProperty_NamesThePropertyAndTheInputAfterIt()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Bye"), Token);

        Assert.Equal(StepWhyKind.Changed, WhyOf(events, "a").Kind);
        Assert.Equal(["property:value"], WhyOf(events, "a").Changed);
        Assert.Equal(["input:text"], WhyOf(events, "u").Changed);
        Assert.Equal(["input:text"], WhyOf(events, "s").Changed);
    }

    [Fact]
    public async Task RunAsync_WithoutTheCache_SaysCacheOff()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Hello"), RunOptions.Default with { UseCache = false }, Token);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.Equal(StepWhyKind.CacheOff, step.Why!.Kind));
    }

    [Fact]
    public async Task RunAsync_RunThisStep_RunsTheTargetAndSaysSo()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Hello"), RunOptions.Default with { TargetWidgetId = "u" }, Token);

        Assert.Equal(["a", "u"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        Assert.Equal(StepWhyKind.CacheHit, WhyOf(events, "a").Kind);
        Assert.Equal((StepWhyKind.RunThisStep, false), (WhyOf(events, "u").Kind, events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "u").FromCache));
    }

    [Fact]
    public async Task RunAsync_RunToHere_StopsAfterTheTargetAndReusesIt()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Hello"), RunOptions.Default with { TargetWidgetId = "u", TargetMode = RunTargetMode.RunToHere }, Token);

        Assert.Equal(["a:True", "u:True"], events.OfType<WidgetSucceeded>().Select(step => $"{step.WidgetId}:{step.FromCache}"));
        Assert.Equal(StepWhyKind.CacheHit, WhyOf(events, "u").Kind);
    }

    [Fact]
    public async Task RunAsync_RunToHereAfterAnEdit_RunsFromTheEditToTheTarget()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), Token);

        var events = await harness.RunAsync(Chain("Bye"), RunOptions.Default with { TargetWidgetId = "u", TargetMode = RunTargetMode.RunToHere }, Token);

        Assert.Equal(["a:False", "u:False"], events.OfType<WidgetSucceeded>().Select(step => $"{step.WidgetId}:{step.FromCache}"));
    }

    [Fact]
    public async Task RunAsync_AnotherScope_ComparesOnlyWithItsOwnSteps()
    {
        var harness = new EngineHarness();
        await harness.RunAsync(Chain("Hello"), RunOptions.Default with { Scope = "project-1/main" }, Token);

        var events = await harness.RunAsync(Chain("Bye"), RunOptions.Default with { Scope = "project-2/main" }, Token);

        Assert.Equal(StepWhyKind.NoEarlierRun, WhyOf(events, "a").Kind);
    }

    [Fact]
    public async Task RunAsync_FailedStep_SaysWhyItRan()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("f", "test.failing")]), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal(StepWhyKind.NoEarlierRun, failed.Why!.Kind);
        Assert.Null(failed.Usage);
    }

    [Fact]
    public async Task RunAsync_StepWithoutModelCalls_HasNoUsage()
    {
        var events = await new EngineHarness().RunAsync(Chain("Hello"), Token);

        Assert.All(events.OfType<WidgetSucceeded>(), step => Assert.Null(step.Usage));
    }
}
