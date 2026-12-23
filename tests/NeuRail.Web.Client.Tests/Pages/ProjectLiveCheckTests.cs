using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;
using Bunit;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>R4.12 on the project page: the server's Check runs as the user edits, and its issues show on the cards.</summary>
public sealed class ProjectLiveCheckTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectLiveCheckTests()
    {
        _project = Api.AddProject("Hello World");
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
    }

    /// <inheritdoc />
    protected override LiveCheckSettings LiveCheck =>
        new(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(30));

    [Fact]
    public void Open_ChecksTheWorkflowWithoutAClickAndShowsTheServersIssueOnItsCard()
    {
        Api.CheckResult = new CheckResultDto(
            [new CheckIssueDto("llm", ValidationIssue.Warning(IssueCodes.SecretInProperty, "The prompt holds what looks like a secret.", "Use an API key.")) { Property = "systemPrompt" }],
            new CostEstimateDto(0, 0, 0, 0, null),
            []);

        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Contains($"CheckWorkflow {_project.Id}", Api.Calls));
        cut.WaitForAssertion(() =>
        {
            var badge = cut.Find("[data-node='llm'] .issues-badge");
            Assert.Contains("warning", badge.ClassName, StringComparison.Ordinal);
            Assert.Equal("Warnings: The prompt holds what looks like a secret. Use an API key. (FCH3011)", badge.GetAttribute("aria-label"));
        });
    }

    [Fact]
    public void Edit_ChecksAgainWithTheEditedWorkflow()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Single(Api.Checks));

        cut.On("#add-widget", each => each.Click());
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(2, Api.Checks.Count));
        Assert.Equal(Api.Checks[0].Document.Widgets.Count + 1, Api.Checks[^1].Document.Widgets.Count);
    }

    private IRenderedComponent<ProjectPage> RenderPage()
    {
        RenderHosts();
        return Render<ProjectPage>(p => p.Add(page => page.Id, _project.Id));
    }
}
