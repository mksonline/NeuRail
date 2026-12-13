using System.Text.Json.Nodes;
using Bunit;
using Flowchemy.Core.Widgets;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Editor;
using Flowchemy.Web.Client.Editor.Properties;
using Flowchemy.Web.Client.Tests.TestDoubles;
using MudBlazor;
using MudBlazor.Extensions;

namespace Flowchemy.Web.Client.Tests.Editor;

/// <summary>The Tool property editor: picks a tool from the workspace and adds its inputs as named inputs (Q14).</summary>
public sealed class ToolPropertyEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.RunTool]);
    private readonly EditorSession _session;

    public ToolPropertyEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.AddNode("flowchemy.run-tool", 0, 0);
        Render<MudPopoverProvider>();
    }

    [Fact]
    public void Registry_FindsTheToolAndPathEditors()
    {
        var registry = new PropertyEditorRegistry();

        Assert.Equal(typeof(ToolPropertyEditor), registry.Find(Editors.Tool));
        Assert.Equal(typeof(TextPropertyEditor), registry.Find(Editors.Path));
    }

    [Fact]
    public async Task Pick_Tool_SetsTheNameAndAddsItsInputs()
    {
        _session.SetTools([Tool("Count", "text", "tone"), Tool("Other")]);
        var cut = RenderField();

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("Count"));

        var node = _model.Find(Id)!;
        Assert.Equal("Count", node.Properties["tool"]?.GetValue<string>());
        Assert.Equal(["text", "tone"], node.NamesOf("inputs"));
        Assert.Contains("Inputs: text, tone. Outputs: result.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pick_AgainAfterAnInputExists_KeepsItOnce()
    {
        _session.SetTools([Tool("Count", "text")]);
        _model.AddNamedInput(Id, "inputs", "text");
        var cut = RenderField();

        await cut.InvokeAsync(() => cut.FindComponent<MudSelect<string>>().Instance.ValueChanged.InvokeAsync("Count"));

        Assert.Equal(["text"], _model.Find(Id)!.NamesOf("inputs"));
    }

    [Fact]
    public void Render_NoTools_SaysWhoAddsThem()
    {
        _model.SetProperty(Id, "tool", JsonValue.Create("Imported"));

        var cut = RenderField();

        Assert.Contains("No tools yet: the administrator adds them on the Tools page.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ImportedName_IsStillListed()
    {
        _session.SetTools([Tool("Count")]);
        _model.SetProperty(Id, "tool", JsonValue.Create("Imported"));

        var cut = RenderField();

        Assert.Equal("Imported", cut.FindComponent<MudSelect<string>>().Instance.GetState(select => select.Value));
    }

    private string Id => _model.Nodes.Single(node => node.Type == "flowchemy.run-tool").Id;

    private static ToolDto Tool(string name, params string[] inputs) => new(
        Guid.NewGuid(), name, null, ToolLanguage.Python, "print(1)", [.. inputs.Select(input => new ToolPortDto(input))], [new ToolPortDto("result")],
        new Dictionary<string, string>(), 30, false, "HASH", DateTime.UnixEpoch, DateTime.UnixEpoch);

    private IRenderedComponent<PropertyField> RenderField()
    {
        var widget = _model.Find(Id)!;
        return Render<PropertyField>(parameters => parameters
            .Add(field => field.Node, widget)
            .Add(field => field.Property, widget.Descriptor!.Properties.Single(each => each.Id == "tool"))
            .AddCascadingValue(_session));
    }
}
