using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>A step fed by a table is reused only while the table is the same: its cells, its columns and their labels (R6.5).</summary>
public sealed class TableReuseTests
{
    private readonly EngineHarness _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkflowDocument Reads(string port, int amount, string label = "internal", string note = "") => Workflow(
        [Node("a", "test.amount", new JsonObject { ["amount"] = amount, ["label"] = label, ["note"] = note }), Node("r", "test.amount-reader")],
        ($"a.{port}", $"r.{port}"));

    private async Task<(string? Text, WidgetSucceeded Step)> RunAsync(WorkflowDocument workflow)
    {
        var events = await _harness.RunAsync(workflow, Token);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var step = events.OfType<WidgetSucceeded>().Single(each => each.WidgetId == "r");
        return (Assert.Single(step.Outputs).Text, step);
    }

    [Fact]
    public async Task RunAsync_ACellChanged_TheStepAfterItRunsAgain()
    {
        await RunAsync(Reads("table", 1));

        var (text, step) = await RunAsync(Reads("table", 2));

        Assert.Equal("2 Internal", text);
        Assert.False(step.FromCache);
        Assert.Equal(["input:table"], step.Why!.Changed);
    }

    [Fact]
    public async Task RunAsync_ALabelChanged_TheStepAfterItRunsAgain()
    {
        await RunAsync(Reads("table", 1));

        Assert.Equal("1 Confidential", (await RunAsync(Reads("table", 1, "confidential"))).Text);
    }

    [Fact]
    public async Task RunAsync_ATableSourcesFloorChanged_TheStepAfterItRunsAgain()
    {
        await RunAsync(Reads("source", 1));

        Assert.Equal("floor Confidential", (await RunAsync(Reads("source", 1, "confidential"))).Text);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("source")]
    public async Task RunAsync_AnEqualTableMadeAgain_ReusesTheStepAfterIt(string port)
    {
        await RunAsync(Reads(port, 1));

        // The note makes the first step run again and give an equal table, another object.
        Assert.True((await RunAsync(Reads(port, 1, note: "again"))).Step.FromCache);
    }
}
