using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>Pinned sample data (DEC-091): a pinned widget and what only feeds it don't run; what follows gets the pin.</summary>
public sealed class PinTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // a → u → s, and b → s2 beside it.
    private static WorkflowDocument Line() => Workflow(
        [Node("a", "test.source", new JsonObject { ["value"] = "hi" }), Node("u", "test.upper"), Node("s", "test.sink")],
        ("a.text", "u.text"),
        ("u.upper", "s.text"));

    [Fact]
    public async Task RunAsync_PinnedWidget_DoesNotRunAndFeedsThePinOn()
    {
        var events = await new EngineHarness().RunAsync(Line(), RunOptions.Default with { Pins = [new PortPin("u", "upper", "PINNED")] }, Token);

        Assert.DoesNotContain(events, runEvent => runEvent is WidgetStarted { WidgetId: "a" });
        var upper = events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "u");
        Assert.Equal((StepWhyKind.Pinned, "PINNED"), (upper.Why!.Kind, upper.Outputs[0].Text));
        Assert.Equal("PINNED", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_PinOfTheWrongType_IsIgnored()
    {
        var events = await new EngineHarness().RunAsync(Line(), RunOptions.Default with { Pins = [new PortPin("u", "upper", 42)] }, Token);

        Assert.Equal(["a", "u", "s"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        Assert.Equal("HI", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_UpstreamThatAlsoFeedsAnUnpinnedWidget_StillRuns()
    {
        var workflow = Workflow(
            [Node("a", "test.source", new JsonObject { ["value"] = "hi" }), Node("u", "test.upper"), Node("s", "test.sink"), Node("s2", "test.sink")],
            ("a.text", "u.text"),
            ("u.upper", "s.text"),
            ("a.text", "s2.text"));

        var events = await new EngineHarness().RunAsync(workflow, RunOptions.Default with { Pins = [new PortPin("u", "upper", "PINNED")] }, Token);

        Assert.Equal(["a", "u", "s", "s2"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        Assert.Equal(StepWhyKind.Pinned, events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "u").Why!.Kind);
    }

    [Fact]
    public async Task RunAsync_WithoutPins_RunsEveryWidget()
    {
        var events = await new EngineHarness().RunAsync(Line(), Token);

        Assert.Equal(["a", "u", "s"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
    }
}
