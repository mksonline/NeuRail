using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// The agent field (R10.6, R10.8): a widget picks an agent of the project, changes it or makes a new one, and the page
/// saves it into the project's Configuration.
/// </summary>
public sealed class AgentPropertyEditorTests : ClientTestContext
{
    private static readonly AgentDefinition Analyst = new() { Name = "Analyst", Assistant = "Local", Model = "qwen3:4b", Role = "critic", Tools = ["totals", "find_order"] };

    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.Agented]);
    private readonly EditorSession _session;
    private readonly List<AgentDefinition> _saved = [];

    public AgentPropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.AddNode("test.agented", 0, 0);
        _session.SetAgents([Analyst, new AgentDefinition { Name = "Writer", Assistant = "Local" }]);
        _session.SetAssistants(["Local", "Claude"]);
        _session.SaveAgent = agent =>
        {
            _saved.Add(agent);
            _session.SetAgents([.. _session.Agents.Where(each => each.Name != agent.Name), agent]);
            return Task.FromResult(true);
        };
    }

    [Fact]
    public void Registry_FindsTheAgentEditor() => Assert.Equal(typeof(AgentPropertyEditor), new PropertyEditorRegistry().Find(Editors.Agent));

    [Fact]
    public void Session_ByDefault_IsOnTheMainWorkflowWithNoAgents()
    {
        var session = new EditorSession(_model, Guid.NewGuid());

        Assert.Equal((WorkflowDocument.MainId, 0, null), (session.WorkflowId, session.Agents.Count, session.SaveAgent));
        Assert.Equal("flow-2", new EditorSession(_model, Guid.NewGuid()) { WorkflowId = "flow-2" }.WorkflowId);
    }

    [Fact]
    public async Task Agent_Chosen_SetsTheNameAndSaysWhatItIs()
    {
        var hosts = RenderHosts();
        var cut = RenderField();

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("Analyst"));

        Assert.Equal("Analyst", _model.Find("agented")!.Properties["agent"]?.GetValue<string>());
        Assert.Equal("Local · qwen3:4b · Critic · 2 tools", cut.Find(".agent-summary").TextContent);
        Assert.NotNull(hosts);
    }

    [Fact]
    public void Agent_NoneInTheProject_SaysToMakeOne()
    {
        RenderHosts();
        _session.SetAgents([]);

        var cut = RenderField();

        Assert.Contains("The project has no agents yet: make one with +.", cut.Markup, StringComparison.Ordinal);
        Assert.True(cut.Find("button[aria-label='Change the agent of Agent']").HasAttribute("disabled"));
        Assert.False(cut.Find("button[aria-label='Make a new agent for Agent']").HasAttribute("disabled"));
    }

    [Fact]
    public void Agent_ImportedNameTheProjectLacks_IsStillListedWithoutASummary()
    {
        RenderHosts();
        _model.SetProperty("agented", "agent", JsonValue.Create("Imported"));

        var cut = RenderField();

        Assert.Equal("Imported", cut.FindComponent<MudSelect<string>>().Instance.GetState(select => select.Value));
        Assert.Empty(cut.FindAll(".agent-summary"));
    }

    [Fact]
    public void Agent_NoPageToSave_CanBePickedButNotMadeOrChanged()
    {
        RenderHosts();
        _session.SaveAgent = null;
        _model.SetProperty("agented", "agent", JsonValue.Create("Analyst"));

        var cut = RenderField();

        Assert.All(cut.FindAll(".picker button"), button => Assert.True(button.HasAttribute("disabled")));
    }

    [Fact]
    public void New_NameAndAssistant_SavesTheAgentAndPicksIt()
    {
        var dialogs = RenderHosts();
        var cut = RenderField();

        cut.On("button[aria-label='Make a new agent for Agent']", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-name")));
        Assert.True(dialogs.Find("#agent-save").HasAttribute("disabled"));
        dialogs.On("#agent-name", each => each.Input("Checker"));
        dialogs.InvokeAsync(() => dialogs.FindComponents<MudSelect<string>>().First(select => select.Instance.Label == "Assistant").Instance.ValueChanged.InvokeAsync("Claude"));
        dialogs.On("#agent-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Checker", _model.Find("agented")!.Properties["agent"]?.GetValue<string>()));
        Assert.Equal(new AgentDefinition { Name = "Checker", Assistant = "Claude" }, Assert.Single(_saved));
    }

    [Fact]
    public void Edit_ChangedInstructions_SavesUnderTheSameName()
    {
        _model.SetProperty("agented", "agent", JsonValue.Create("analyst"));
        var dialogs = RenderHosts();
        var cut = RenderField();

        cut.On("button[aria-label='Change the agent of Agent']", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-instructions")));
        Assert.True(dialogs.Find("#agent-name").HasAttribute("disabled"));
        dialogs.On("#agent-instructions", each => each.Change("Cite the table."));
        dialogs.On("#agent-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Single(_saved));
        Assert.Equal(("Analyst", "Cite the table.", "critic", "qwen3:4b"), (_saved[0].Name, _saved[0].Instructions, _saved[0].Role, _saved[0].Model));
        Assert.Equal(["totals", "find_order"], _saved[0].Tools);
        Assert.Equal("Analyst", _model.Find("agented")!.Properties["agent"]?.GetValue<string>());
    }

    [Fact]
    public void Edit_SaveRefused_KeepsTheFieldAsItWas()
    {
        _session.SaveAgent = _ => Task.FromResult(false);
        _model.SetProperty("agented", "agent", JsonValue.Create("Writer"));
        var dialogs = RenderHosts();
        var cut = RenderField();

        cut.On("button[aria-label='Make a new agent for Agent']", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#agent-name")));
        dialogs.On("#agent-name", each => each.Input("Checker"));
        dialogs.InvokeAsync(() => dialogs.FindComponents<MudSelect<string>>().First(select => select.Instance.Label == "Assistant").Instance.ValueChanged.InvokeAsync("Local"));
        dialogs.On("#agent-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#agent-name")));
        Assert.Equal("Writer", _model.Find("agented")!.Properties["agent"]?.GetValue<string>());
    }

    [Theory]
    [InlineData(null, null, null, 0, "no assistant")]
    [InlineData("Local", null, null, 1, "Local · 1 tool")]
    [InlineData("Local", "m", "teacher", 0, "Local · m · Teacher")]
    public void Summary_SaysTheAssistantModelRoleAndTools(string? assistant, string? model, string? role, int tools, string expected)
    {
        var agent = new AgentDefinition { Name = "A", Assistant = assistant, Model = model, Role = role, Tools = [.. Enumerable.Range(0, tools).Select(i => $"t{i}")] };

        Assert.Equal(expected, AgentText.Summary(agent));
    }

    private IRenderedComponent<PropertyField> RenderField()
    {
        var widget = _model.Find("agented")!;
        _session.SetTools([new ToolDto(Guid.NewGuid(), "totals", "Adds up", ToolLanguage.Python, "print(1)", [], [], new Dictionary<string, string>(), 30, false, "HASH", DateTime.UnixEpoch, DateTime.UnixEpoch)]);
        return Render<PropertyField>(parameters => parameters
            .Add(field => field.Node, widget)
            .Add(field => field.Property, widget.Descriptor!.Properties.Single(each => each.Id == "agent"))
            .AddCascadingValue(_session));
    }
}
