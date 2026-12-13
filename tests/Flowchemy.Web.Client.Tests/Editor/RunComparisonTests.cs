using Flowchemy.Core.Runs;
using Flowchemy.Web.Client.Editor;

namespace Flowchemy.Web.Client.Tests.Editor;

/// <summary>Two runs compared step by step (R1.58): the canvas order, then steps only one run has.</summary>
public sealed class RunComparisonTests
{
    [Fact]
    public void Of_TwoRuns_PairsTheStepsAndMarksTheChangedOnes()
    {
        var current = Monitor(
            new WidgetSucceeded("a", [new OutputPreview("text", "text", "Hello")], 1),
            new WidgetSucceeded("b", [new OutputPreview("text", "text", "New")], 1),
            new WidgetSucceeded("c", [], 1));
        var other = Monitor(
            new WidgetSucceeded("a", [new OutputPreview("text", "text", "Hello")], 2),
            new WidgetSucceeded("b", [new OutputPreview("text", "text", "Old")], 1),
            new WidgetSucceeded("gone", [], 1));

        var steps = RunComparison.Of(current, other, ["a", "b", "c"]);

        Assert.Equal(["a", "b", "c", "gone"], steps.Select(step => step.WidgetId));
        Assert.Equal([false, true, true, true], steps.Select(step => step.Changed));
    }

    [Fact]
    public void Of_SameOutputsButAnotherPublishedResult_IsChanged()
    {
        var current = Monitor(new WidgetSucceeded("out", [], 1), new ResultPublished("out", "Greeting", "text", System.Text.Json.JsonSerializer.SerializeToElement("Hi Ada")));
        var other = Monitor(new WidgetSucceeded("out", [], 1), new ResultPublished("out", "Greeting", "text", System.Text.Json.JsonSerializer.SerializeToElement("Hi World")));

        var step = Assert.Single(RunComparison.Of(current, other, ["out"]));

        Assert.True(step.Changed);
        Assert.Equal(["Hi Ada"], step.CurrentResults);
        Assert.Equal(["Hi World"], step.OtherResults);
    }

    private static RunMonitor Monitor(params RunEvent[] events)
    {
        var monitor = new RunMonitor(id => id);
        foreach (var runEvent in events)
        {
            monitor.Apply(runEvent);
        }

        return monitor;
    }
}
