using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Variables in the editor (R9.8 to R9.10): its rows, the outputs that follow them, and what a rename or removal does to links.</summary>
public sealed class VariablesEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.Variables]);
    private readonly EditorSession _session;

    public VariablesEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.AddNode("flowchemy.start", 0, 0);
        _model.AddNode("flowchemy.llm-chat", 400, 0);
        _session.SetResources([], [], WorkspaceNames.Of(["Region", "Currency"], [], []).WithProject(new ProjectConfiguration { Variables = [new("Region", "EMEA")] }));
    }

    private EditorNode Start => _model.Find("start")!;

    [Fact]
    public void Rename_KeepsTheLinkAndTheResultsName_InTheFileToo()
    {
        Set((null, new("Note") { Value = "Hi" }), (null, new("Year") { Value = "2026" }));
        Assert.Null(_model.Connect(new("start", "note"), new("llm-chat", "prompt")));
        var named = _model.ToDocument();
        _model.Load(named with { Widgets = [named.Widgets[0] with { Result = new ResultSettings { Outputs = new Dictionary<string, string> { ["note"] = "The note" } } }, named.Widgets[1]] });

        Set((1, new("Year") { Value = "2026" }), (0, new("Remark") { Value = "Hi" }));

        var document = _model.ToDocument();
        Assert.Equal([new Link("start.remark", "llm-chat.prompt")], document.Links);
        Assert.Equal("The note", document.Widgets[0].Result!.Outputs!["remark"]);
        Assert.Equal(["values", "year", "remark"], Start.Outputs.Select(port => port.Id));
        Assert.DoesNotContain(_model.IssuesOf(_model.Find("llm-chat")!), issue => issue.Code == IssueCodes.UnknownPort);
    }

    [Fact]
    public void Rename_ThroughANameWithoutAnOutput_KeepsTheLinkOnceTheNameIsGood()
    {
        // "Hire year" can't name a variable: the link stays where it was, reported, and follows the next good name.
        Set((null, new("Note") { Value = "Hi" }), (null, new("Year") { Value = "2026" }));
        _model.Connect(new("start", "note"), new("llm-chat", "prompt"));

        Set((0, new("Hire year") { Value = "Hi" }), (1, new("Year") { Value = "2026" }));
        Assert.Equal(["note"], _model.LostOutputsOf(Start));
        Set((1, new("Year") { Value = "2027" }), (0, new("Hire year") { Value = "Hi" }));
        Set((0, new("Year") { Value = "2027" }), (1, new("HireYear") { Value = "Hi" }));

        Assert.Equal([new Link("start.hireYear", "llm-chat.prompt")], _model.ToDocument().Links);
        Assert.Empty(_model.LostOutputsOf(Start));
    }

    [Fact]
    public void Rename_AfterAnotherVariableTookTheOutput_LeavesTheLinkWithThatOne()
    {
        Set((null, new("Note") { Value = "Hi" }));
        _model.Connect(new("start", "note"), new("llm-chat", "prompt"));

        Set((0, new("My note") { Value = "Hi" }));
        Set((0, new("My note") { Value = "Hi" }), (null, new("Note") { Value = "New" }));
        Set((0, new("MyNote") { Value = "Hi" }), (1, new("Note") { Value = "New" }));

        Assert.Equal([new Link("start.note", "llm-chat.prompt")], _model.ToDocument().Links);
    }

    [Fact]
    public void Remove_ALinkedVariable_ReportsTheLink_AndTheCardStillShowsWhereItCameFrom()
    {
        Set((null, new("Note") { Value = "Hi" }));
        _model.Connect(new("start", "note"), new("llm-chat", "prompt"));

        Set();

        var issue = Assert.Single(_model.IssuesOf(_model.Find("llm-chat")!), issue => issue.Code == IssueCodes.UnknownPort);
        Assert.Contains("\"note\" of Variables, which isn't there any more", issue.Message, StringComparison.Ordinal);
        Assert.Equal(["note"], _model.LostOutputsOf(Start));
        var cut = Render<NodeCard>(parameters => parameters.Add(card => card.Node, Start).AddCascadingValue(_session));
        Assert.Contains("note (removed)", cut.Find(".port-row.lost").TextContent, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("[data-port-out='note']"));
    }

    // Two rows of one name share an output, which is the first one's: renaming the second takes no link along.
    [Fact]
    public void Rename_TheSecondOfTwoWithOneName_LeavesTheLinkWithTheFirst()
    {
        Set((null, new("Note") { Value = "1" }), (null, new("Note") { Value = "2" }));
        _model.Connect(new("start", "note"), new("llm-chat", "prompt"));

        Set((0, new("Note") { Value = "1" }), (1, new("Other") { Value = "2" }));

        Assert.Equal("start.note", _model.ToDocument().Links[0].From);
    }

    [Fact]
    public void RunInputs_AreTheRowsThatAreAsked()
    {
        Set((null, new("Year") { From = VariableSource.Run, Type = VariableType.Number, Required = true, Value = "2026" }), (null, new("Note") { Value = "Hi" }));

        Assert.Equal([new RunInput("Year", VariableType.Number, true, "2026")], _model.RunInputs());
    }

    [Theory]
    [InlineData(VariableSource.Here, "Region", "Replaces the project's Region in this workflow.")]
    [InlineData(VariableSource.Run, "Currency", "Replaces the workspace's Currency in this workflow.")]
    [InlineData(VariableSource.Project, "Region", "Replaces the workspace's Region in this workflow.")]
    [InlineData(VariableSource.Workspace, "Region", null)]
    [InlineData(VariableSource.Here, "Note", null)]
    public void ReplacedBy_ARow_NamesTheNextPlaceThatHasIt(VariableSource from, string name, string? text) =>
        Assert.Equal(text, _model.ReplacedBy(new VariableRow(name) { From = from, Value = "x" }));

    [Fact]
    public void IssuesOf_Rows_SaySharedVariablesThatAreMissing_AndNamesADefaultUses()
    {
        Set(
            (null, new("Nowhere") { From = VariableSource.Project }), (null, new("Currency") { From = VariableSource.Workspace }),
            (null, new("Year") { From = VariableSource.Run, Value = "$var:Unknown" }), (null, new("Copy") { Value = "$var:Region" }));

        Assert.Equal(
            ["The project has no variable named Nowhere.", "This workspace has no variable named \"Unknown\"."],
            _model.IssuesOf(Start).Select(issue => issue.Message));
        Assert.All(_model.IssuesOf(Start), issue => Assert.Equal("rows", issue.Target!.Property));
    }

    [Fact]
    public void Editor_AddNameAndValue_WritesTheRow_AndAnUnnamedOneWaits()
    {
        var cut = RenderEditor();

        cut.On("button:contains('Add variable')", each => each.Click());
        Assert.Null(Start.Properties["rows"]);
        cut.On("input[aria-label='Name of variable 1']", each => each.Change("Note"));
        cut.On("input[aria-label='Value of Note']", each => each.Change("Hello"));

        Assert.Equal("""[{"name":"Note","value":"Hello"}]""", Start.Properties["rows"]!.ToJsonString());
    }

    [Fact]
    public async Task Editor_ValueFromTheProject_DropsTheTypedOne_AndSaysWhatItReplaces()
    {
        Set((null, new("Region") { Value = "typed" }));
        var cut = RenderEditor();
        Assert.Contains("Replaces the project's Region", cut.Markup, StringComparison.Ordinal);

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<VariableSource>>().Instance.ValueChanged.InvokeAsync(VariableSource.Project));

        Assert.Equal("""[{"name":"Region","from":"project"}]""", Start.Properties["rows"]!.ToJsonString());
        Assert.Contains("Replaces the workspace's Region", cut.Markup, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[aria-label='Value of Region']"));
    }

    [Fact]
    public void Editor_EmptiedName_KeepsTheNameItHad()
    {
        Set((null, new("Note") { Value = "Hi" }));
        var cut = RenderEditor();

        cut.On("input[aria-label='Name of variable 1']", each => each.Change(" "));

        Assert.Equal("Note", VariableRow.ReadAll(Start.Properties["rows"])[0].Name);
    }

    [Fact]
    public void Editor_TextWithLineBreaks_IsEditedOnSeveralLines()
    {
        Set((null, new("Note") { Value = "One\nTwo" }));

        Assert.NotNull(RenderEditor().Find("textarea[aria-label='Value of Note']"));
    }

    [Fact]
    public void ProjectVariables_TypedInTheConfiguration_AreRaised_AndASecretIsRefusedAtOnce()
    {
        IReadOnlyList<ProjectVariable> raised = [];
        var cut = Render<ProjectVariableList>(parameters => parameters
            .Add(list => list.Variables, [new ProjectVariable("Region", "EMEA")]).Add(list => list.VariablesChanged, value => raised = value));

        cut.On("#configuration-variable-add", each => each.Click());
        cut.On("#configuration-variable-name-1", each => each.Change("Token"));
        cut.On("#configuration-variable-value-1", each => each.Change("sk-abcdefghijklmnopqrstuvwx"));

        Assert.Equal(["Region", "Token"], raised.Select(variable => variable.Name));
        Assert.Contains("looks like a secret", cut.Markup, StringComparison.Ordinal);
    }

    private void Set(params (int? Was, VariableRow Row)[] rows) => _model.SetVariableRows("start", rows);

    private IRenderedComponent<VariablesPropertyEditor> RenderEditor() => Render<VariablesPropertyEditor>(parameters => parameters
        .Add(editor => editor.Node, Start).Add(editor => editor.Property, Start.Descriptor!.Properties[0]).AddCascadingValue(_session));
}
