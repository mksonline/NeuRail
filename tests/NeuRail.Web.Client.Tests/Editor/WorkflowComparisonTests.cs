using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>What changed between two versions of a workflow (R8.5), in the words the History dialog shows.</summary>
public sealed class WorkflowComparisonTests
{
    private static WorkflowDocument Base { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [Text("a", "Hello"), Text("b", "World") with { Label = "Second" }],
        Links = [new Link("a.text", "b.in")],
        Viewport = new Viewport(0, 0, 1),
    };

    [Fact]
    public void Of_TheSameContentWithAnotherView_IsNoChange()
    {
        var changes = WorkflowComparison.Of(Base, Base with { Viewport = new Viewport(40, 50, 2) }, TestWidgets.All);

        Assert.Empty(changes);
    }

    [Fact]
    public void Of_WidgetsAddedAndRemoved_NamesThemByTypeAndLabel()
    {
        var to = Base with { Widgets = [Base.Widgets[0], Text("c", "New")], Links = [] };

        var changes = WorkflowComparison.Of(Base, to, TestWidgets.All);

        Assert.Equal(
            [
                (WorkflowChangeKind.Added, "c", "Added Text Input (c)."),
                (WorkflowChangeKind.Removed, "b", "Removed Text Input \"Second\"."),
                (WorkflowChangeKind.Removed, null, "Unlinked a.text → b.in."),
            ],
            changes.Select(change => (change.Kind, change.WidgetId, change.Text)));
    }

    [Fact]
    public void Of_AChangedWidget_ListsWhatChangedByThePanelsNames()
    {
        var changed = Text("a", "Goodbye") with
        {
            Version = 2,
            Label = "Greeting",
            Inputs = new Dictionary<string, InputSettings> { ["in"] = new() { Combine = InputCombine.Concatenate } },
            Breakpoints = ["before"],
        };
        var to = Base with { Widgets = [changed, Base.Widgets[1]] };

        var change = Assert.Single(WorkflowComparison.Of(Base, to, TestWidgets.All));

        Assert.Equal(
            (WorkflowChangeKind.Changed, "a", "Changed Text Input \"Greeting\": version 1 to 2, its label, Text, how its inputs combine, its breakpoints."),
            (change.Kind, change.WidgetId, change.Text));
    }

    [Fact]
    public void Of_LinksFramesMovesAndTheName_AreEachSaid()
    {
        var to = Base with
        {
            Name = "Report",
            Widgets = [Base.Widgets[0] with { Position = new Position(900, 900) }, Base.Widgets[1]],
            Links = [new Link("a.text", "b.in") { Name = "greeting" }],
            Frames = [new Frame { Id = "f", Owner = "b", Position = new Position(0, 0), Size = new CanvasSize(300, 200), Widgets = ["a"] }],
        };

        var changes = WorkflowComparison.Of(Base, to, TestWidgets.All);

        Assert.Equal(
            [
                "The workflow was renamed from \"Main\" to \"Report\".",
                "Linked a.text → b.in as greeting.",
                "Unlinked a.text → b.in.",
                "The frames changed: which widgets a loop or group holds, or where its frame is.",
                "1 widget was moved.",
            ],
            changes.Select(change => change.Text));
    }

    [Fact]
    public void Of_AnUnknownWidgetType_UsesItsTypeIdAndPropertyIds()
    {
        var before = Base with { Widgets = [new WidgetNode { Id = "x", Type = "community.thing", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["mode"] = "fast" } }], Links = [] };
        var after = before with { Widgets = [before.Widgets[0] with { Properties = new JsonObject { ["mode"] = "slow" } }] };

        var change = Assert.Single(WorkflowComparison.Of(before, after, TestWidgets.All));

        Assert.Equal("Changed community.thing (x): mode.", change.Text);
    }

    private static WidgetNode Text(string id, string text) => new()
    {
        Id = id,
        Type = TestWidgets.TextInput.TypeId,
        Version = 1,
        Position = new Position(100, 100),
        Properties = new JsonObject { ["value"] = text },
    };
}
