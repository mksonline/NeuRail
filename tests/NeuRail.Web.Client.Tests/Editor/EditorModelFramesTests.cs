using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Frames in the editor (R2.17) and the run inputs Start declares (R2.18).</summary>
public sealed class EditorModelFramesTests
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.ForEach, TestWidgets.Start]);

    private static PortAddress At(string address) => PortAddress.TryParse(address, out var port) ? port : throw new ArgumentException(address);

    [Fact]
    public void Load_ThenToDocument_KeepsTheFrames()
    {
        var workflow = Looped();

        _model.Load(workflow);

        Assert.Equal(WorkflowSerializer.Write(workflow), WorkflowSerializer.Write(_model.ToDocument()));
    }

    [Fact]
    public void ToDocument_WithoutFrames_LeavesThemOut()
    {
        _model.AddNode("flowchemy.text-input", 0, 0);

        Assert.Null(_model.ToDocument().Frames);
    }

    [Fact]
    public void AddNode_ForEach_CreatesItsFrameToTheRight()
    {
        var node = _model.AddNode("flowchemy.for-each", 48, 96);

        var frame = Assert.Single(_model.Frames);
        Assert.Equal(("frame-1", node.Id), (frame.Id, frame.Owner));
        Assert.Equal((48 + 336d, 96d), (frame.X, frame.Y));
        Assert.Equal(EditorModel.NewFrameSize, new CanvasSize(frame.Width, frame.Height));
    }

    [Fact]
    public void AddNode_InsideAFrame_JoinsIt()
    {
        _model.AddNode("flowchemy.for-each", 0, 0);

        var inside = _model.AddNode("flowchemy.prompt-template", 360, 48);

        Assert.Equal([inside.Id], _model.Frames[0].Members);
    }

    [Fact]
    public void MoveNode_IntoAndOutOfAFrame_ChangesWhatItHolds()
    {
        _model.AddNode("flowchemy.for-each", 0, 0);
        var node = _model.AddNode("flowchemy.prompt-template", 0, 480);

        _model.MoveNode(node.Id, 384, 72);
        Assert.Equal([node.Id], _model.Frames[0].Members);

        _model.MoveNode(node.Id, 0, 960);
        Assert.Empty(_model.Frames[0].Members);
    }

    [Fact]
    public void MoveNode_AFrameWidgetIntoAnotherFrame_DoesntJoinIt()
    {
        _model.AddNode("flowchemy.for-each", 0, 0);
        var second = _model.AddNode("flowchemy.for-each", 0, 960);

        _model.MoveNode(second.Id, 384, 72);

        Assert.All(_model.Frames, frame => Assert.Empty(frame.Members));
    }

    [Fact]
    public void MoveFrame_MovesItsWidgetsByAsMuch()
    {
        _model.Load(Looped());
        var member = _model.Find("line")!;
        var (x, y) = (member.X, member.Y);

        _model.MoveFrame("frame-1", _model.Frames[0].X + 48, _model.Frames[0].Y + 24);

        Assert.Equal((x + 48, y + 24), (member.X, member.Y));
        Assert.True(_model.IsDirty);
    }

    [Fact]
    public void ResizeFrame_SnapsAndKeepsTheSmallestSize()
    {
        _model.AddNode("flowchemy.for-each", 0, 0);

        _model.ResizeFrame("frame-1", 10, 10);

        Assert.Equal(EditorModel.MinFrameSize, new CanvasSize(_model.Frames[0].Width, _model.Frames[0].Height));
    }

    [Fact]
    public void RemoveNode_TheFrameWidget_RemovesItsFrameButKeepsItsWidgets()
    {
        _model.Load(Looped());

        _model.RemoveNode("each");

        Assert.Empty(_model.Frames);
        Assert.NotNull(_model.Find("line"));
    }

    [Fact]
    public void RemoveNode_AWidgetInAFrame_TakesItOut()
    {
        _model.Load(Looped());

        _model.RemoveNode("line");

        Assert.Empty(_model.Frames[0].Members);
    }

    [Fact]
    public void CheckLink_LoopBackIntoTheResult_IsAllowed()
    {
        _model.Load(Looped() with { Links = [new Link("each.item", "line.input")] });

        Assert.Null(_model.CheckLink(At("line.prompt"), At("each.result")));
    }

    [Fact]
    public void CheckLink_FromAFrameWidgetIntoAnOtherInputOfItsOwner_IsALoop()
    {
        _model.Load(Looped() with { Links = [new Link("each.item", "line.input")] });

        Assert.Contains("loop", _model.CheckLink(At("line.prompt"), At("each.list")));
    }

    [Fact]
    public void RunInputs_StartEntries_AreParsedOnceEach()
    {
        var start = _model.AddNode("flowchemy.start", 0, 0);
        _model.SetProperty(start.Id, "inputs", new JsonObject { ["margin"] = "number, required = 0.08", ["Margin"] = "text", ["bad"] = "colour" });

        var input = Assert.Single(_model.RunInputs());

        Assert.Equal(("margin", VariableType.Number, true, "0.08"), (input.Name, input.Type, input.Required, input.Default));
    }

    private static WorkflowDocument Looped() => new()
    {
        Id = WorkflowDocument.MainId,
        Name = "Main",
        Widgets =
        [
            new WidgetNode { Id = "each", Type = "flowchemy.for-each", Version = 1, Position = new Position(0, 0) },
            new WidgetNode { Id = "line", Type = "flowchemy.prompt-template", Version = 1, Position = new Position(384, 72) },
        ],
        Links = [new Link("each.item", "line.input"), new Link("line.prompt", "each.result")],
        Frames =
        [
            new Frame { Id = "frame-1", Owner = "each", Position = new Position(336, 0), Size = new CanvasSize(720, 384), Widgets = ["line"] },
        ],
        Viewport = new Viewport(0, 0, 1),
    };
}
