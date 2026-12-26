using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The project's agents on its page (R10.6, DEC-172): the editor has the project's agents and the ones opening an older
/// workflow made, saving one stores it in the project's Configuration, and Save stores the made ones.
/// </summary>
public sealed class ProjectAgentsTests : ClientTestContext
{
    private static readonly AgentDefinition Analyst = new() { Name = "Analyst", Assistant = "Local" };
    private static readonly AgentDefinition Made = new() { Name = "LLM Chat", Assistant = "Local", Temperature = 0.7 };

    private readonly ProjectDto _project;

    public ProjectAgentsTests()
    {
        _project = Api.AddProject("Hello World") with { Configuration = new ProjectConfiguration { WidgetTimeoutSeconds = 45, Agents = [Analyst] } };
        Api.Projects[0] = _project;
    }

    [Fact]
    public void Load_ProjectWithAgents_GivesThemToTheEditor()
    {
        var session = SessionOf(RenderPage());

        Assert.Equal([Analyst], session.Agents);
        Assert.NotNull(session.SaveAgent);
    }

    [Fact]
    public void Load_OlderWorkflow_AddsTheAgentsTheUpgradeMade_ExceptANameTheProjectHas()
    {
        Api.WorkflowAgents[_project.Id] = [Made, Analyst with { Model = "other" }];

        var session = SessionOf(RenderPage());

        Assert.Equal([Analyst, Made], session.Agents);
    }

    [Fact]
    public async Task SaveAgent_New_StoresItWithTheRestOfTheConfiguration()
    {
        var cut = RenderPage();
        var session = SessionOf(cut);
        var writer = new AgentDefinition { Name = "Writer", Assistant = "Local", Role = "teacher" };

        var saved = await cut.InvokeAsync(() => session.SaveAgent!(writer));

        Assert.True(saved);
        var stored = Api.Projects[0].Configuration!;
        Assert.Equal((45, 2), (stored.WidgetTimeoutSeconds, stored.Agents!.Count));
        Assert.Equal([Analyst, writer], session.Agents);
    }

    [Fact]
    public async Task SaveAgent_ChangedUnderAnotherCase_ReplacesTheOneOfThatName()
    {
        var cut = RenderPage();
        var session = SessionOf(cut);
        var changed = Analyst with { Name = "analyst", Instructions = "Cite the table." };

        await cut.InvokeAsync(() => session.SaveAgent!(changed));

        Assert.Equal([changed], Api.Projects[0].Configuration!.Agents);
        Assert.Equal([changed], session.Agents);
    }

    [Fact]
    public async Task SaveAgent_OneTheUpgradeMade_StoresItAndKeepsTheOtherMadeOnesShown()
    {
        var other = Made with { Name = "Extract" };
        Api.WorkflowAgents[_project.Id] = [Made, other];
        var cut = RenderPage();
        var session = SessionOf(cut);

        await cut.InvokeAsync(() => session.SaveAgent!(Made with { Model = "qwen3:4b" }));

        Assert.Equal(["Analyst", "LLM Chat"], Api.Projects[0].Configuration!.Agents!.Select(agent => agent.Name));
        Assert.Equal(["Analyst", "LLM Chat", "Extract"], session.Agents.Select(agent => agent.Name));
        Assert.Equal("qwen3:4b", session.Agents[1].Model);
    }

    [Fact]
    public async Task SaveAgent_ServerRefuses_SaysWhyAndKeepsTheAgents()
    {
        var cut = RenderPage();
        var session = SessionOf(cut);
        Api.FailWith(nameof(INeuRailApi.ConfigureProjectAsync), new ApiException("The project's configuration is too large.", 400));

        var saved = await cut.InvokeAsync(() => session.SaveAgent!(new AgentDefinition { Name = "Writer", Assistant = "Local" }));

        Assert.False(saved);
        Assert.Equal([Analyst], session.Agents);
        Assert.Equal("The project's configuration is too large.", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public void Save_WithAgentsTheUpgradeMade_ReadsTheProjectAgainForTheStoredOnes()
    {
        Api.Workflows[_project.Id] = (1, new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "a", Type = TestWidgets.TextInput.TypeId, Version = 1, Position = new Position(0, 0) }],
        });
        Api.WorkflowAgents[_project.Id] = [Made];
        var cut = RenderPage();
        var session = SessionOf(cut);
        cut.On(_ => session.Model.MoveNode("a", 48, 48));

        cut.On("button#save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(2, Api.Calls.Count(call => call == $"GetProject {_project.Id}")));
        cut.WaitForAssertion(() => Assert.Equal([Analyst, Made], session.Agents));
        Assert.Equal([Analyst, Made], Api.Projects[0].Configuration!.Agents);
    }

    private static EditorSession SessionOf(IRenderedComponent<ProjectPage> cut) => cut.FindComponent<WorkflowCanvas>().Instance.Session;

    private IRenderedComponent<ProjectPage> RenderPage() => Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
}
