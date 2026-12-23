using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;
using Bunit;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>Draft and final runs in the editor (R3.20, DEC-089): the mode menu, the request, Render final and the terminal line.</summary>
public sealed class ProjectDraftRunTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectDraftRunTests()
    {
        _project = Api.AddProject("Hello World");
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        Api.RunEvents.Clear();
        Api.RunEvents.AddRange([new RunStarted("run-1", "main") { Mode = RunMode.Draft, Sample = SampleOptions.Default }, new RunCompleted(RunStatus.Succeeded, [], 10)]);
    }

    [Fact]
    public void Run_NoWidgetWithADraftProfile_IsFinalWithoutAMenu()
    {
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        Assert.Equal("Run", cut.Find("#run-start").TextContent.Trim());
        Assert.Empty(cut.FindAll("#run-mode"));

        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(RunMode.Final, Assert.Single(Api.RunRequests).Mode));
    }

    [Fact]
    public void Run_WidgetWithADraftProfile_RunsADraftAndOffersRenderFinal()
    {
        DraftProfileOnLlmChat();
        var cut = RenderPage();
        cut.On("#run", each => each.Click());

        Assert.Equal("Run draft", cut.Find("#run-start").TextContent.Trim());
        Assert.Contains("LLM Chat: Markdown only", cut.Find("#run-mode").GetAttribute("title"), StringComparison.Ordinal);
        cut.On("#run-start", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#run-final")));
        Assert.Equal(RunMode.Draft, Assert.Single(Api.RunRequests).Mode);
        Assert.Contains("Run started · DRAFT · 20 % Smart.", cut.Find("#console").TextContent, StringComparison.Ordinal);

        Api.RunEvents[0] = new RunStarted("run-2", "main");
        cut.On("#run-final", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(2, Api.RunRequests.Count));
        Assert.Equal(RunMode.Final, Api.RunRequests[1].Mode);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#run-final")));
    }

    [Fact]
    public void ModeMenu_PickFinal_RunsFinal()
    {
        DraftProfileOnLlmChat();
        RenderHosts();
        var cut = RenderPage();
        cut.On("#run", each => each.Click());
        cut.On("#run-mode button", each => each.Click());

        MenuItem("Final").Click();

        Assert.Equal("Run", cut.Find("#run-start").TextContent.Trim());
        cut.On("#run-start", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(RunMode.Final, Assert.Single(Api.RunRequests).Mode));
    }

    [Theory]
    [InlineData(RunMode.Final, false, "Run started.")]
    [InlineData(RunMode.Draft, false, "Run started · DRAFT. Drafts save files with a .draft mark; use Render final for the real thing.")]
    [InlineData(RunMode.PlanPreview, false, "Run started · PLAN PREVIEW. Outputs show their plan and save nothing.")]
    [InlineData(RunMode.Draft, true, "Run started · DRAFT · 50 % Spread. Drafts save files with a .draft mark; use Render final for the real thing.")]
    public void StartedText_Mode_NamesIt(RunMode mode, bool sampled, string text) =>
        Assert.Equal(text, RunMonitor.StartedText(new RunStarted("r", "main") { Mode = mode, Sample = sampled ? new SampleOptions(50, SampleStrategy.Spread) : null }));

    [Fact]
    public void EstimateText_WithADraft_GivesItsCostToo()
    {
        var estimate = new CostEstimateDto(4, 0, null, 800, null) { Draft = new CostEstimateDto(1, 0, null, 200, null) };

        Assert.Equal(
            "Cost: 4 model calls, 0 to a provider that isn't local. Up to 800 tokens out, from the output limits. Run once for a fuller estimate. A draft: 1 model call, up to 200 tokens out.",
            StepInspector.EstimateText(estimate));
    }

    private void DraftProfileOnLlmChat()
    {
        var index = Api.Widgets.FindIndex(widget => widget.TypeId == "flowchemy.llm-chat");
        Api.Widgets[index] = Api.Widgets[index] with { DraftProfile = "Markdown only" };
    }

    private IRenderedComponent<ProjectPage> RenderPage() =>
        Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
}
