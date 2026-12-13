using Flowchemy.Core.Validation;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Editor;

namespace Flowchemy.Web.Client.Tests.Editor;

/// <summary>Check's summary and cost estimate in words (R1.58).</summary>
public sealed class CheckTextTests
{
    private static readonly CostEstimateDto NoModel = new(0, 0, null, null, null);

    [Fact]
    public void CheckSummary_NoIssues_SaysReady()
    {
        Assert.Equal("No problems found: the workflow is ready to run.", StepInspector.CheckSummary(new CheckResultDto([], NoModel, [])));
    }

    [Fact]
    public void CheckSummary_OnlyWarnings_SaysItCanRun()
    {
        var check = new CheckResultDto([new CheckIssueDto(null, ValidationIssue.Warning("x", "a")), new CheckIssueDto(null, ValidationIssue.Warning("x", "b"))], NoModel, []);

        Assert.Equal("2 warnings. The workflow can run; read them first.", StepInspector.CheckSummary(check));
    }

    [Fact]
    public void EstimateText_NoModelStep_SaysSo()
    {
        Assert.Equal("Cost: no step calls a model.", StepInspector.EstimateText(NoModel));
    }

    [Fact]
    public void EstimateText_OnlyOutputLimits_SaysToRunOnce()
    {
        Assert.Equal(
            "Cost: 2 model calls, 1 to a provider that isn't local. Up to 4,096 tokens out, from the output limits. Run once for a fuller estimate.",
            StepInspector.EstimateText(new CostEstimateDto(2, 1, null, 4096, null)));
    }

    [Fact]
    public void EstimateText_NothingKnown_AsksForARun()
    {
        Assert.Equal("Cost: 1 model call, 0 to a provider that isn't local. Run once for a token estimate.", StepInspector.EstimateText(new CostEstimateDto(1, 0, null, null, null)));
    }

    [Fact]
    public void Helpers_Null_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => StepInspector.CheckSummary(null!));
        Assert.Throws<ArgumentNullException>(() => StepInspector.EstimateText(null!));
        Assert.Throws<ArgumentNullException>(() => StepInspector.CheckIssues(null!));
    }
}
