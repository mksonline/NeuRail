using Bunit;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// M8 on the project page (demo steps 17, 18 and 24): Check with its issues and cost estimate, a stored run from
/// Executions in the Step Inspector, two runs compared step by step, and Save as template.
/// </summary>
public sealed class ProjectExecutionTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectExecutionTests()
    {
        _project = Api.AddProject("Hello World", "First try", category: "Demos");
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
    }

    [Fact]
    public void Check_Pressed_SendsTheCanvasAndShowsIssuesWithTheEstimate()
    {
        Api.CheckResult = new CheckResultDto(
            [
                ValidationIssue.Error(IssueCodes.ConfidentialToExternal, "LLM Chat would send content from the Confidential store Secret outside.", "Use a local credential.").On("llm"),
                ValidationIssue.Warning(IssueCodes.ToolNotConfirmed, "Confirm the tool."),
            ],
            new CostEstimateDto(1, 1, 120, 40, FakeNeuRailApi.Now),
            [new WidgetUpgradeDto("greeting", 1, 2)]);
        var cut = RenderPage();

        cut.On("button#check", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#check-result")));
        Assert.Equal(4, Assert.Single(Api.Checks).Document.Widgets.Count);
        Assert.Equal("1 error and 1 warning. Errors stop the run: fix them first.", cut.Find("#check-summary").TextContent);
        Assert.StartsWith("Cost: 1 model call, 1 to a provider that isn't local. About 120 tokens in and 40 out", cut.Find("#check-estimate").TextContent, StringComparison.Ordinal);
        var lines = cut.FindAll("#check-issues li");
        Assert.Equal(3, lines.Count);
        Assert.Contains(IssueCodes.ConfidentialToExternal, lines[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("version 1; this server has version 2", lines[2].TextContent, StringComparison.Ordinal);
        Assert.Contains("Issues (2)", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_ServerRefuses_ShowsTheMessage()
    {
        Api.FailWith(nameof(IEditorApi.CheckWorkflowAsync), new ApiException("Bad", 400, new Dictionary<string, string[]> { ["document"] = ["The workflow has no widgets."] }));
        var cut = RenderPage();

        cut.On("button#check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["The workflow has no widgets."], SnackbarMessages));
        Assert.Empty(cut.FindAll("#inspector"));
    }

    [Fact]
    public void StoredRun_InTheAddress_ShowsItInTheInspector()
    {
        var run = Api.AddRun(_project, events:
        [
            new RunStarted("r", "main"),
            new WidgetSucceeded("llm", [new OutputPreview("response", "text", "ECHO: Hi")], 10),
            new WidgetSucceeded("removed", [], 1),
            new RunCompleted(RunStatus.Succeeded, [], 20),
        ]);
        Api.StoredRuns[0] = run with { Labels = new Dictionary<string, string> { ["removed"] = "Old step" } };

        var cut = RenderPage(run.Run.Id);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#stored-run")));
        Assert.Equal("Finished in 20 ms.", cut.Find("#run-status").TextContent);
        Assert.Contains("Old step finished in 1 ms.", cut.Find("#console").TextContent, StringComparison.Ordinal);
        Assert.Contains("run-succeeded", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);

        cut.On("#stored-clear", each => each.Click());

        Assert.Empty(cut.FindAll("#stored-run"));
        Assert.Empty(cut.FindAll("#console li"));
    }

    [Theory]
    [InlineData(RunStage.Queued, "This run hasn't started yet: it waits for a place.")]
    [InlineData(RunStage.Running, "This run hasn't ended yet.")]
    public void StoredRun_ThatHasntEnded_SaysSoAndNeverThatItWasCancelled(RunStage stage, string expected)
    {
        // Audit, Iteration 8: Executions lists live runs (R8.18), and a live run has no record to replay yet.
        var run = Api.AddRun(_project, events: []);
        Api.StoredRuns[0] = run with { Run = run.Run with { Stage = stage } };

        var cut = RenderPage(run.Run.Id);

        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Find("#console").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("cancelled", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StoredRun_InTheAddress_StaysWhenTheCallerAlsoHasALiveRun()
    {
        // Audit, Iteration 8: the page follows the caller's live run when it opens, but not over a run it was asked to show.
        var run = Api.AddRun(_project);
        Api.ActiveRun = new ActiveRunDto("live", FakeNeuRailApi.Now, null);

        var cut = RenderPage(run.Run.Id);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#stored-run")));
        Assert.Empty(Api.Followed);
        Assert.Equal("Finished in 42 ms.", cut.Find("#run-status").TextContent);
    }

    [Fact]
    public void StoredRun_Deleted_SaysSo()
    {
        var cut = RenderPage(Guid.NewGuid());

        cut.WaitForAssertion(() => Assert.Equal(["That run was deleted."], SnackbarMessages));
        Assert.Empty(cut.FindAll("#inspector"));
    }

    [Fact]
    public void Compare_TwoRunsInTheAddress_HighlightsTheChangedSteps()
    {
        var newer = Api.AddRun(_project, startedAt: FakeNeuRailApi.Now.AddHours(1), events:
        [
            new WidgetSucceeded("greeting", [new OutputPreview("prompt", "text", "Hello")], 3),
            new WidgetSucceeded("llm", [new OutputPreview("response", "text", "ECHO: Hello")], 10),
            new RunCompleted(RunStatus.Succeeded, [], 20),
        ]);
        var older = Api.AddRun(_project, events:
        [
            new WidgetSucceeded("greeting", [new OutputPreview("prompt", "text", "Hello")], 4),
            new WidgetFailed("llm", "No model.", null),
            new RunCompleted(RunStatus.Failed, [], 15),
        ]);

        var cut = RenderPage(newer.Run.Id, older.Run.Id);

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#compare")));
        var rows = cut.FindAll("#compare li");
        Assert.Equal(["false", "true"], rows.Select(row => row.GetAttribute("data-changed")));
        Assert.Contains("ECHO: Hello", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Compared with the stored run from", cut.Find("#compare-title").TextContent, StringComparison.Ordinal);

        cut.On("#compare-stop", each => each.Click());

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#compare")));
    }

    [Fact]
    public void SaveAsTemplate_Saved_SendsTheTitleAndSaysWhere()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());
        ClickMenuItem("Save as template");

        dialogs.WaitForAssertion(() => Assert.Equal("Hello World", dialogs.Find("#project-name").GetAttribute("value")));
        Assert.Contains("Shown on the template's tile in the Marketplace", dialogs.Markup, StringComparison.Ordinal);
        Assert.Empty(Popovers.FindAll(".mud-menu-item"));
        dialogs.On("#project-name", each => each.Input("Greeter"));
        dialogs.On("#project-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"SaveTemplate {_project.Id}|Greeter|First try|Demos", Api.Calls));
        Assert.Equal(["Saved \"Greeter\" to the Marketplace."], SnackbarMessages);
    }

    // Executions opens a run with ?run= and two runs with ?run=&compare=.
    private IRenderedComponent<ProjectPage> RenderPage(Guid? run = null, Guid? compare = null)
    {
        var query = run is null ? string.Empty : $"?run={run}" + (compare is null ? string.Empty : $"&compare={compare}");
        Navigation.NavigateTo($"projects/{_project.Id}{query}");
        return Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
    }
}
