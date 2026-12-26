using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Engine.Tests.SampleWidgets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// The project's agents in a run (R10.8, DEC-172): the engine serves them to widgets, and what depended on a widget's own
/// model settings reads the agent it names: the step's reuse, its time limit and whether it may ask.
/// </summary>
public sealed class AgentRunTests
{
    private static readonly AgentDefinition Analyst = new() { Name = "Analyst", Assistant = "Local", Instructions = "Cite the table." };
    private static readonly AgentDefinition Clerk = new() { Name = "Clerk", Assistant = "Local", Tools = ["find_order"] };

    private readonly FakeTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("analyst", "a succeeded: text=Analyst on Local with 0 tools, of 2")]
    [InlineData("Clerk", "a succeeded: text=Clerk on Local with 1 tools, of 2")]
    [InlineData("Gone", "a succeeded: text=nobody of 2")]
    public async Task RunAsync_WidgetNamesAnAgent_GetsItFromTheRunsAgents(string name, string expected)
    {
        var events = await new EngineHarness().RunAsync(Named(name), new RunOptions { Agents = [Analyst, Clerk] }, Token);

        Assert.Contains(expected, events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_NoAgentsGiven_ServesAnEmptyList()
    {
        var events = await new EngineHarness().RunAsync(Named("Analyst"), Token);

        Assert.Contains("a succeeded: text=nobody of 0", events.Select(EngineHarness.Describe));
    }

    [Fact]
    public async Task RunAsync_AgentChanged_StepIsNotReusedFromTheCache()
    {
        var harness = new EngineHarness();
        var options = new RunOptions { UseCache = true, Agents = [Analyst] };

        await harness.RunAsync(Named("Analyst"), options, Token);
        var same = await harness.RunAsync(Named("Analyst"), options, Token);
        var changed = await harness.RunAsync(Named("Analyst"), options with { Agents = [Analyst with { Instructions = "Be brief." }] }, Token);

        Assert.True(Assert.Single(same.OfType<WidgetSucceeded>()).FromCache);
        Assert.False(Assert.Single(changed.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_AgentsAssistantEdited_StepIsNotReusedFromTheCache()
    {
        var references = new Stamps { Values = { ["assistant:Local"] = "1" } };
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time).AddWidgetService<TimeProvider>()
            .AddSingleton<IWorkspaceReferences>(references)
            .BuildServiceProvider();
        var harness = new EngineHarness(services: services, time: _time);
        var options = new RunOptions { UseCache = true, Agents = [Analyst] };

        await harness.RunAsync(Named("Analyst"), options, Token);
        var same = await harness.RunAsync(Named("Analyst"), options, Token);
        references.Values["assistant:Local"] = "2";
        var edited = await harness.RunAsync(Named("Analyst"), options, Token);

        Assert.True(Assert.Single(same.OfType<WidgetSucceeded>()).FromCache);
        Assert.False(Assert.Single(edited.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_AgentWithTools_IsNeverReusedFromTheCache()
    {
        // Its tools may change something outside the run, and a person may answer differently (DEC-140).
        var harness = new EngineHarness();
        var options = new RunOptions { UseCache = true, Agents = [Clerk] };

        await harness.RunAsync(Named("Clerk"), options, Token);
        var second = await harness.RunAsync(Named("Clerk"), options, Token);

        Assert.False(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    [Theory]
    [InlineData("Clerk", "600 seconds")]
    [InlineData("Analyst", "5 seconds")]
    [InlineData("Gone", "5 seconds")]
    public async Task RunAsync_AgentWithTools_HasTheTimeOfALoop(string name, string expected)
    {
        // DEC-142: a loop asks the model many times in one step, whichever widget runs it.
        var harness = new EngineHarness(new EngineOptions { WidgetTimeoutSeconds = 5, ToolLoopTimeoutSeconds = 600 }, time: _time);
        var workflow = Workflow([Node("a", "test.agented", new JsonObject { ["agent"] = name, ["wait"] = true })]);
        await using var events = harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, new RunOptions { Agents = [Analyst, Clerk] }, Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());

        var next = events.MoveNextAsync().AsTask();
        _time.Advance(TimeSpan.FromSeconds(600));

        Assert.True(await next);
        Assert.Equal($"Agented didn't finish within {expected}.", Assert.IsType<WidgetFailed>(events.Current).Message);
    }

    [Theory]
    [InlineData("""{ "agent": "Clerk" }""", true)]
    [InlineData("""{ "agent": "clerk " }""", true)]
    [InlineData("""{ "agent": "Analyst" }""", false)]
    [InlineData("""{ "agent": "Gone" }""", false)]
    [InlineData("{}", false)]
    public void MayAsk_OnlyWhenTheNamedAgentHasTools(string properties, bool expected)
    {
        var descriptor = WidgetDescriptor.Create<AgentedWidget>();
        var node = JsonNode.Parse(properties)!.AsObject();

        Assert.Equal(expected, descriptor.MayAsk(node, [Analyst, Clerk]));
        Assert.False(descriptor.MayAsk(node, null));
        Assert.False(descriptor.MayAsk(node));
    }

    [Fact]
    public void MayAsk_WidgetsOwnToolList_CountsWithoutAnAgent() =>
        Assert.True(WidgetDescriptor.Create<WaitingToolsWidget>().MayAsk(JsonNode.Parse("""{ "tools": ["find_order"] }""")!.AsObject(), []));

    private static WorkflowDocument Named(string agent) => Workflow([Node("a", "test.agented", new JsonObject { ["agent"] = agent })]);

    private sealed class Stamps : IWorkspaceReferences
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken) => Task.FromResult(ApiKeyGrant.Missing(use.Name));

        public Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken) =>
            Task.FromResult(Values.GetValueOrDefault($"{editor}:{name}"));
    }
}
