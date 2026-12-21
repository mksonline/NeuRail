using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// M7 run rules: a widget whose required component is missing fails with FCH5008 before it runs (optional ones never
/// stop it), and steps that read stores or run tools are never reused from the step cache.
/// </summary>
public sealed class RequirementsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_RequiredComponentMissing_FailsWithFch5008WithoutRunning()
    {
        var checker = new FakeChecker { Missing = { "gpu" } };

        var events = await Harness(checker).RunAsync(Workflow([Node("n", "test.needy")]), Token);

        var failed = Assert.Single(events.OfType<WidgetFailed>());
        Assert.Equal("Needy: gpu is missing.", failed.Message);
        Assert.Equal("Install gpu.", failed.Recommendation);
        Assert.Equal(IssueCodes.RequirementMissing, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
        Assert.Equal(IssueCodes.RequirementMissing, Assert.Single(events.OfType<WidgetFailed>()).Code);
        Assert.Empty(events.OfType<WidgetSucceeded>());
        Assert.Equal(["gpu"], checker.Checked);
    }

    [Fact]
    public async Task RunAsync_OnlyOptionalComponentMissing_Runs()
    {
        var checker = new FakeChecker { Missing = { "ocr" } };

        var events = await Harness(checker).RunAsync(Workflow([Node("n", "test.needy")]), Token);

        Assert.Single(events.OfType<WidgetSucceeded>());
        Assert.DoesNotContain("ocr", checker.Checked);
    }

    [Fact]
    public async Task RunAsync_PlanPreviewOfAWidgetWithAPlanStage_SkipsTheRenderRequirement()
    {
        var checker = new FakeChecker { Missing = { "gpu" } };

        var events = await Harness(checker).RunAsync(Workflow([Node("n", "test.planner")]), new RunOptions { Mode = RunMode.PlanPreview }, Token);

        Assert.Single(events.OfType<WidgetSucceeded>());
        Assert.Empty(checker.Checked);
    }

    [Theory]
    [InlineData("test.planner", RunMode.Draft)]
    [InlineData("test.needy", RunMode.PlanPreview)]
    public async Task RunAsync_DraftOrNoPlanStage_StillChecksTheRequirement(string type, RunMode mode)
    {
        var checker = new FakeChecker { Missing = { "gpu" } };

        var events = await Harness(checker).RunAsync(Workflow([Node("n", type)]), new RunOptions { Mode = mode }, Token);

        Assert.Equal(IssueCodes.RequirementMissing, Assert.Single(events.OfType<IssueRaised>()).Issue.Code);
        Assert.Empty(events.OfType<WidgetSucceeded>());
    }

    [Fact]
    public async Task RunAsync_NoChecker_Runs()
    {
        var events = await new EngineHarness().RunAsync(Workflow([Node("n", "test.needy")]), Token);

        Assert.Single(events.OfType<WidgetSucceeded>());
    }

    [Fact]
    public async Task RunAsync_StoreStep_IsNeverCached()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("s", "test.store-reader", new JsonObject { ["store"] = "$store:Docs" })]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);

        Assert.False(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_StepThatReadsKnowledge_IsNeverCached()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("k", "test.knowledge"), Node("a", "test.ask")], ("k.knowledge", "a.knowledge"));
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);

        Assert.Equal([("k", true), ("a", false)], second.OfType<WidgetSucceeded>().Select(step => (step.WidgetId, step.FromCache)));
    }

    [Fact]
    public async Task RunAsync_OnlyOneOutputLinked_TheWidgetSkipsTheOther()
    {
        var events = await new EngineHarness().RunAsync(
            Workflow([Node("t", "test.two-outputs"), Node("s", "test.sink")], ("t.first", "s.text")), Token);

        var step = events.OfType<WidgetSucceeded>().Single(succeeded => succeeded.WidgetId == "t");
        Assert.Equal(["first"], step.Outputs.Select(output => output.PortId));
    }

    [Fact]
    public async Task RunAsync_OutputLinkedSinceTheCachedRun_RunsTheStepAgain()
    {
        var harness = new EngineHarness();
        var options = new RunOptions { UseCache = true };
        await harness.RunAsync(Workflow([Node("t", "test.two-outputs"), Node("s", "test.sink")], ("t.first", "s.text")), options, Token);

        var second = await harness.RunAsync(
            Workflow([Node("t", "test.two-outputs"), Node("s", "test.sink"), Node("u", "test.sink")], ("t.first", "s.text"), ("t.second", "u.text")),
            options,
            Token);

        var step = second.OfType<WidgetSucceeded>().Single(succeeded => succeeded.WidgetId == "t");
        Assert.False(step.FromCache);
        Assert.Equal(["first", "second"], step.Outputs.Select(output => output.PortId));
    }

    [Fact]
    public async Task RunAsync_OrdinaryStep_IsStillCached()
    {
        var harness = new EngineHarness();
        var workflow = Workflow([Node("n", "test.needy")]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);

        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    private static EngineHarness Harness(IRequirementChecker checker)
    {
        var time = new FakeTimeProvider();
        var services = new ServiceCollection().AddSingleton<TimeProvider>(time).AddWidgetService<TimeProvider>().AddSingleton(checker).BuildServiceProvider();
        return new EngineHarness(services: services, time: time);
    }

    private sealed class FakeChecker : IRequirementChecker
    {
        public HashSet<string> Missing { get; } = [];

        public List<string> Checked { get; } = [];

        public Task<RequirementProblem?> CheckAsync(RequirementDescriptor requirement, CancellationToken cancellationToken)
        {
            Checked.Add(requirement.Component);
            return Task.FromResult(Missing.Contains(requirement.Component)
                ? new RequirementProblem($"{requirement.Component} is missing.", $"Install {requirement.Component}.")
                : null);
        }
    }
}
