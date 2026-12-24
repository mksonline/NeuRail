using System.Text.Json.Nodes;
using NeuRail.Core.Runs;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>The time limit of a widget type (DEC-143): it replaces both general limits, and a project can only lower it.</summary>
public sealed class WidgetTimeoutTests
{
    private const string Plain = "test.waiting";
    private const string WithTools = "test.waiting-tools";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, 0, Plain, null, 120)]
    [InlineData(null, 0, WithTools, null, 600)]
    [InlineData(Plain, 900, Plain, null, 900)]
    [InlineData(Plain, 5, Plain, null, 5)]
    [InlineData(WithTools, 900, WithTools, null, 900)]
    [InlineData(WithTools, 60, WithTools, null, 60)]
    [InlineData(WithTools, 900, Plain, null, 120)]
    [InlineData(Plain, 900, WithTools, null, 600)]
    [InlineData(WithTools, 900, WithTools, 30, 30)]
    [InlineData(WithTools, 20, WithTools, 30, 20)]
    public async Task RunAsync_LimitOfAWidgetType_CountsForThatTypeOnly(string? named, int seconds, string type, int? project, int expected)
    {
        var options = named is null ? new EngineOptions() : new EngineOptions { WidgetTimeouts = new Dictionary<string, int> { [named] = seconds } };
        var harness = new EngineHarness(options);
        var properties = type == WithTools ? new JsonObject { ["tools"] = new JsonArray("find_order") } : [];
        await using var events = harness.Runner.RunAsync(
            Workflow([Node("w", type, properties)]), EngineHarness.WorkspaceId, new RunOptions { WidgetTimeoutSeconds = project }, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        harness.Time.Advance(TimeSpan.FromSeconds(expected - 1));
        Assert.False(next.IsCompleted);
        harness.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.True(await next);
        Assert.EndsWith($"didn't finish within {expected} seconds.", Assert.IsType<WidgetFailed>(events.Current).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void WidgetTimeouts_BelowOne_StopTheHostWithTheSettingAndTheType(int seconds)
    {
        var options = new EngineOptions { WidgetTimeouts = new Dictionary<string, int> { ["test.fine"] = 1, ["test.waiting-tools"] = seconds } };

        var atStart = Assert.Throws<ArgumentOutOfRangeException>(() => new ServiceCollection().AddNeuRailEngine(options));
        var direct = Assert.Throws<ArgumentOutOfRangeException>(() => new EngineHarness(options));

        Assert.Contains($"Flowchemy:Limits:WidgetTimeouts gives \"test.waiting-tools\" {seconds} seconds.", atStart.Message, StringComparison.Ordinal);
        Assert.Equal(atStart.Message, direct.Message);
    }
}
