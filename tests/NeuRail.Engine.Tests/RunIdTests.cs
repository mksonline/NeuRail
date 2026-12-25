using System.Text.Json.Nodes;
using NeuRail.Core.Runs;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>A run's id (R8.8): a host that saves a run before it starts gives the run its id; otherwise the runner makes one.</summary>
public sealed class RunIdTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_WithARunId_StartsTheRunUnderIt()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("a", "test.source", new JsonObject { ["value"] = "Hello" }), Node("s", "test.sink")], ("a.text", "s.text"));

        var events = await harness.RunAsync(workflow, new RunOptions { RunId = "0123456789abcdef0123456789abcdef" }, Token);

        Assert.Equal("0123456789abcdef0123456789abcdef", Assert.IsType<RunStarted>(events[0]).RunId);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Contains(harness.Logger.Entries, entry => entry.EventId.Id == 2001 && entry.Message.Contains("0123456789abcdef0123456789abcdef", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("has a space")]
    [InlineData("line\nbreak")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void RunAsync_WithAnIdThatIsEmptyTooLongOrHasWhiteSpace_ThrowsBeforeRunning(string runId)
    {
        var runner = new EngineHarness().Runner;

        Assert.Throws<ArgumentException>(() => runner.RunAsync(Workflow([]), EngineHarness.WorkspaceId, new RunOptions { RunId = runId }, Token));
    }
}
