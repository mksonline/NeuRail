using System.Text.Json.Nodes;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Versions of a brief, recorded at Save (R1.52), and the default assistant of new widgets (R1.24).</summary>
public sealed class EditorModelVersionsTests
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.Brief, TestWidgets.Assisted]);

    [Fact]
    public void RecordVersions_NewText_AddsVersionOne()
    {
        var node = _model.AddNode("test.brief", 0, 0);
        _model.SetProperty(node.Id, "brief", "Explain {input}.");

        Assert.Equal(1, _model.RecordVersions());

        Assert.Equal([(1, "Explain {input}.")], EditorModel.Versions(node.Properties["versions"]));
    }

    [Fact]
    public void RecordVersions_SameTextAgain_AddsNothing()
    {
        var node = _model.AddNode("test.brief", 0, 0);
        _model.SetProperty(node.Id, "brief", "One");
        _model.RecordVersions();
        var changes = _model.Changes;

        Assert.Equal(0, _model.RecordVersions());
        Assert.Equal(changes, _model.Changes);
    }

    [Fact]
    public void RecordVersions_EmptyText_AddsNothing()
    {
        var node = _model.AddNode("test.brief", 0, 0);
        _model.SetProperty(node.Id, "brief", "  ");

        Assert.Equal(0, _model.RecordVersions());
        Assert.Null(node.Properties["versions"]);
    }

    [Fact]
    public void RecordVersions_PastTheLimit_KeepsTheLatestTenNumberedOn()
    {
        var node = _model.AddNode("test.brief", 0, 0);
        for (var i = 1; i <= EditorModel.MaxVersions + 2; i++)
        {
            _model.SetProperty(node.Id, "brief", $"Text {i}");
            _model.RecordVersions();
        }

        var versions = EditorModel.Versions(node.Properties["versions"]);

        Assert.Equal(EditorModel.MaxVersions, versions.Count);
        Assert.Equal((3, "Text 3"), versions[0]);
        Assert.Equal((12, "Text 12"), versions[^1]);
    }

    [Fact]
    public void RecordVersions_WidgetWithoutVersions_IsLeftAlone()
    {
        var node = _model.AddNode("flowchemy.prompt-template", 0, 0);
        _model.SetProperty(node.Id, "template", "Hello");

        Assert.Equal(0, _model.RecordVersions());
    }

    [Fact]
    public void Versions_OddEntries_AreSkippedAndSorted()
    {
        var value = new JsonObject { ["2"] = "b", ["x"] = "skip", ["0"] = "skip", ["1"] = "a", ["3"] = 5 };

        Assert.Equal([(1, "a"), (2, "b")], EditorModel.Versions(value));
        Assert.Empty(EditorModel.Versions(new JsonArray()));
    }

    [Fact]
    public void AddNode_DefaultAssistant_PresetsTheAssistantField()
    {
        _model.DefaultAssistant = "Reviewer";

        var assisted = _model.AddNode("test.assisted", 0, 0);
        var other = _model.AddNode("flowchemy.text-input", 0, 0);

        Assert.Equal("Reviewer", assisted.Properties["assistant"]?.GetValue<string>());
        Assert.False(other.Properties.ContainsKey("assistant"));
    }
}
