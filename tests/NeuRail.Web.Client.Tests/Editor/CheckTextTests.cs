using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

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

    [Fact]
    public void CheckIssues_Upgrades_UseTheUpgradeCodeAndAreNotSaidTwice()
    {
        // R4.17: a widget Check upgraded says what changed in the migration's words; the plain version line is for the rest.
        var check = new CheckResultDto(
            [new CheckIssueDto("deck", NeuRail.Core.Validation.ValidationIssue.Info(NeuRail.Core.Validation.IssueCodes.WidgetMigrated, "Widget \"deck\" was version 1 and is now version 2. Its Store moved."))],
            new CostEstimateDto(0, 0, 0, 0, null),
            [new WidgetUpgradeDto("deck", 1, 2), new WidgetUpgradeDto("other", 1, 3)]);

        var lines = StepInspector.CheckIssues(check);

        Assert.Equal(2, lines.Count);
        Assert.Equal(("deck", "Widget \"deck\" was version 1 and is now version 2. Its Store moved."), (lines[0].WidgetId, lines[0].Issue.Message));
        Assert.Equal(("other", NeuRail.Core.Validation.IssueCodes.WidgetMigrated, "This widget is version 1; this server has version 3."), (lines[1].WidgetId, lines[1].Issue.Code, lines[1].Issue.Message));
    }
}
