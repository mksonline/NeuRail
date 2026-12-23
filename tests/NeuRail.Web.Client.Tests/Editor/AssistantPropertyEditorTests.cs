using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Roles;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Editor.Properties;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>The Assistant, Role, Role dials and Versions property editors (R1.36, R1.37, R1.52).</summary>
public sealed class AssistantPropertyEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.Brief, TestWidgets.Assisted]);
    private readonly EditorSession _session;

    public AssistantPropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.AddNode("test.assisted", 0, 0);
        _model.AddNode("test.brief", 0, 0);
        Render<MudPopoverProvider>();
    }

    [Fact]
    public void Registry_FindsTheNewEditors()
    {
        var registry = new PropertyEditorRegistry();

        Assert.Equal(typeof(AssistantPropertyEditor), registry.Find(Editors.Assistant));
        Assert.Equal(typeof(RolePropertyEditor), registry.Find(Editors.Role));
        Assert.Equal(typeof(RoleDialsPropertyEditor), registry.Find(Editors.RoleDials));
        Assert.Equal(typeof(VersionsPropertyEditor), registry.Find(Editors.Versions));
    }

    [Fact]
    public async Task Assistant_Chosen_SetsTheName()
    {
        _session.SetAssistants(["Reviewer", "Teacher"]);
        var cut = RenderField("assisted", "assistant");

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("Teacher"));

        Assert.Equal("Teacher", _model.Find("assisted")!.Properties["assistant"]?.GetValue<string>());
    }

    [Fact]
    public void Assistant_NoneInTheWorkspace_SaysWhereToAddOne()
    {
        var cut = RenderField("assisted", "assistant");

        Assert.Contains("No assistants yet: add one on the Assistants page.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Assistant_ImportedNameNotInTheWorkspace_IsStillListed()
    {
        _session.SetAssistants(["Reviewer"]);
        _model.SetProperty("assisted", "assistant", JsonValue.Create("Imported"));

        var cut = RenderField("assisted", "assistant");

        Assert.Equal("Imported", cut.FindComponent<MudSelect<string>>().Instance.GetState(select => select.Value));
    }

    [Fact]
    public async Task Credential_Optional_CanBeClearedToSwitchToAnAssistant()
    {
        _session.SetResources(["Local Ollama"], [], WorkspaceNames.Of([], [], []));
        _model.SetProperty("assisted", "credential", JsonValue.Create("Local Ollama"));
        var cut = RenderField("assisted", "credential");
        var select = cut.FindComponent<MudSelect<string>>();

        await cut.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(null));

        Assert.True(select.Instance.Clearable);
        Assert.False(_model.Find("assisted")!.IsSet("credential"));
    }

    [Fact]
    public void RoleDials_NoRole_SaysToPickOne()
    {
        var cut = RenderField("assisted", "roleDials");

        Assert.Contains("Pick a role to tune its dials.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RoleDials_RoleChosen_ShowsItsDialsAndSavesALevel()
    {
        var role = RoleCatalog.Find("critic")!;
        _model.SetProperty("assisted", "role", JsonValue.Create(role.Id));
        var cut = RenderField("assisted", "roleDials");

        await cut.InvokeAsync(() => cut.FindComponents<MudSlider<int>>()[0].Instance.ValueChanged.InvokeAsync(5));

        Assert.Equal(role.Dials.Count, cut.FindComponents<MudSlider<int>>().Count);
        Assert.Equal("5", _model.Find("assisted")!.Properties["roleDials"]![role.Dials[0].Id]!.GetValue<string>());
    }

    [Fact]
    public async Task Role_Chosen_SetsItsId()
    {
        var cut = RenderField("assisted", "role");

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("teacher"));

        Assert.Equal("teacher", _model.Find("assisted")!.Properties["role"]?.GetValue<string>());
    }

    [Fact]
    public void Versions_None_SaysWhenOneIsKept()
    {
        var cut = RenderField("brief", "versions");

        Assert.Contains("No versions yet", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Versions_Restore_PutsTheOldTextBack()
    {
        _model.SetProperty("brief", "brief", JsonValue.Create("First"));
        _model.RecordVersions();
        _model.SetProperty("brief", "brief", JsonValue.Create("Second"));
        _model.RecordVersions();
        var cut = RenderField("brief", "versions");

        Assert.Contains("The text is version 2.", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("current", cut.Find(".current").TextContent);
        cut.On("button[aria-label='Restore version 1']", each => each.Click());

        Assert.Equal("First", _model.Find("brief")!.Properties["brief"]?.GetValue<string>());
    }

    [Fact]
    public void Versions_TextChangedSinceTheLatest_SaysSavingKeepsIt()
    {
        _model.SetProperty("brief", "brief", JsonValue.Create("First"));
        _model.RecordVersions();
        _model.SetProperty("brief", "brief", JsonValue.Create("Draft"));

        var cut = RenderField("brief", "versions");

        Assert.Contains("saving keeps it as a new one", cut.Markup, StringComparison.Ordinal);
        Assert.NotNull(cut.Find("button[aria-label='Restore version 1']"));
    }

    private IRenderedComponent<PropertyField> RenderField(string node, string property)
    {
        var widget = _model.Find(node)!;
        return Render<PropertyField>(parameters => parameters
            .Add(field => field.Node, widget)
            .Add(field => field.Property, widget.Descriptor!.Properties.Single(each => each.Id == property))
            .AddCascadingValue(_session));
    }
}
