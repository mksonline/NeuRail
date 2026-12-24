using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Editor;

// Frames (R2.17, DEC-074): a frame widget such as For Each owns a box on the canvas, and the widgets inside it run once
// per item. Dragging the widget in creates its frame, moving the frame moves its widgets, and dropping a widget in or
// out of the box changes what it holds. In a frame whose owner calls its helpers (DEC-145) they run when it asks, and
// dropping one in or out also draws or removes its two links.
public sealed partial class EditorModel
{
    /// <summary>The most frames a workflow may hold, as the import allows.</summary>
    public const int MaxFrames = Core.Serialization.ProjectReadOptions.DefaultMaxFramesPerWorkflow;

    /// <summary>A new frame's size, in canvas pixels: room for two cards side by side.</summary>
    public static readonly CanvasSize NewFrameSize = new(720, 384);

    /// <summary>The smallest a frame may be resized to.</summary>
    public static readonly CanvasSize MinFrameSize = new(336, 216);

    // Where on a card the editor looks to tell whether it sits in a frame: the middle of its header.
    private const double CardAnchorX = 150;
    private const double CardAnchorY = 20;

    private readonly List<EditorFrame> _frames = [];

    /// <summary>Gets the frames, in workflow order.</summary>
    public IReadOnlyList<EditorFrame> Frames => _frames;

    /// <summary>Finds the frame a widget owns.</summary>
    /// <param name="ownerId">The frame widget's id.</param>
    /// <returns>The frame, or <see langword="null"/>.</returns>
    public EditorFrame? FrameOf(string ownerId) => _frames.Find(frame => frame.Owner == ownerId);

    /// <summary>Finds the frame a widget sits in.</summary>
    /// <param name="memberId">The widget's id.</param>
    /// <returns>The frame, or <see langword="null"/> when the widget isn't in one.</returns>
    public EditorFrame? FrameHolding(string memberId) => _frames.Find(frame => frame.Members.Contains(memberId));

    /// <summary>Moves a frame, and the widgets in it by as much, snapped to the grid.</summary>
    /// <param name="id">The frame id.</param>
    /// <param name="x">The new left edge.</param>
    /// <param name="y">The new top edge.</param>
    public void MoveFrame(string id, double x, double y)
    {
        if (_frames.Find(frame => frame.Id == id) is not { } frame)
        {
            return;
        }

        var dx = Snap(x) - frame.X;
        var dy = Snap(y) - frame.Y;
        if (dx == 0 && dy == 0)
        {
            return;
        }

        frame.X += dx;
        frame.Y += dy;
        foreach (var member in frame.Members.Select(Find).OfType<EditorNode>())
        {
            member.X += dx;
            member.Y += dy;
            Touch(member, raise: false);
        }

        Touch(null);
    }

    /// <summary>Resizes a frame, snapped to the grid and no smaller than <see cref="MinFrameSize"/>.</summary>
    /// <param name="id">The frame id.</param>
    /// <param name="width">The new width.</param>
    /// <param name="height">The new height.</param>
    public void ResizeFrame(string id, double width, double height)
    {
        if (_frames.Find(frame => frame.Id == id) is not { } frame)
        {
            return;
        }

        var newWidth = Math.Clamp(Snap(width), MinFrameSize.Width, 100_000);
        var newHeight = Math.Clamp(Snap(height), MinFrameSize.Height, 100_000);
        if (newWidth == frame.Width && newHeight == frame.Height)
        {
            return;
        }

        frame.Width = newWidth;
        frame.Height = newHeight;
        Touch(null);
    }

    private void LoadFrames(IReadOnlyList<Frame>? frames)
    {
        _frames.Clear();
        foreach (var frame in frames ?? [])
        {
            _frames.Add(new EditorFrame(frame.Id, frame.Owner)
            {
                X = frame.Position.X,
                Y = frame.Position.Y,
                Width = frame.Size.Width,
                Height = frame.Size.Height,
                Members = [.. frame.Widgets],
            });
        }
    }

    private List<Frame>? FramesToDocument() => _frames.Count == 0
        ? null
        : [.. _frames.Select(frame => new Frame
        {
            Id = frame.Id,
            Owner = frame.Owner,
            Position = new Position(frame.X, frame.Y),
            Size = new CanvasSize(frame.Width, frame.Height),
            Widgets = [.. frame.Members],
        })];

    // A new frame widget gets its frame to its right; any other new widget joins the frame it lands in.
    private void AddedNode(EditorNode node)
    {
        if (node.Descriptor?.Frame is not null)
        {
            _frames.Add(new EditorFrame(NewFrameId(), node.Id)
            {
                X = node.X + 336,
                Y = node.Y,
                Width = NewFrameSize.Width,
                Height = NewFrameSize.Height,
            });
        }
        else
        {
            UpdateMembership(node);
        }
    }

    private void CheckFrameRoom(string typeId)
    {
        if (_catalog[typeId].Frame is not null && _frames.Count >= MaxFrames)
        {
            throw new InvalidOperationException($"A workflow holds at most {MaxFrames} frames.");
        }
    }

    // A widget dropped inside a frame joins it, and dropped outside leaves it. Frame widgets never join a frame: a
    // frame inside a frame isn't supported.
    private void UpdateMembership(EditorNode node)
    {
        var current = FrameHolding(node.Id);
        var landed = node.Descriptor?.Frame is not null || FrameOf(node.Id) is not null
            ? null
            : _frames.Find(frame => frame.Owner != node.Id && frame.Contains(node.X + CardAnchorX, node.Y + CardAnchorY));
        if (current == landed)
        {
            return;
        }

        if (current is not null)
        {
            current.Members.Remove(node.Id);
            foreach (var link in HelperLinks(current, node).Where(link => _links.Remove(link)).ToList())
            {
                Touch(Find(link.From.WidgetId), raise: false);
                Touch(Find(link.To.WidgetId), raise: false);
            }
        }

        if (landed is not null)
        {
            landed.Members.Add(node.Id);
            foreach (var link in HelperLinks(landed, node).Where(link => CheckLink(link.From, link.To) is null && (link.From.WidgetId == node.Id || LinksInto(node.Id, link.To.PortId).Count == 0)).ToList())
            {
                _links.Add(link);
                Touch(Find(link.From.WidgetId), raise: false);
                Touch(Find(link.To.WidgetId), raise: false);
            }
        }
    }

    // A helper's two links (DEC-145): the owner's task into its first required input, and its first output back. None in
    // a frame that runs once per item, or for a widget that can't be a helper.
    private IEnumerable<EditorLink> HelperLinks(EditorFrame frame, EditorNode node)
    {
        if (Find(frame.Owner)?.Descriptor?.Frame is { CallsHelpers: true } calls && node.Descriptor is { IsHelper: true } helper
            && helper.Inputs.FirstOrDefault(port => port.Required) is { } task && helper.Outputs.Count > 0)
        {
            yield return new EditorLink(new PortAddress(frame.Owner, calls.ItemOutput), new PortAddress(node.Id, task.Id), null);
            yield return new EditorLink(new PortAddress(node.Id, helper.Outputs[0].Id), new PortAddress(frame.Owner, calls.ResultInput), null);
        }
    }

    // Removing a frame widget removes its frame, leaving its widgets on the canvas; removing a widget takes it out of
    // its frame.
    private void RemovedNode(string id)
    {
        _frames.RemoveAll(frame => frame.Owner == id);
        FrameHolding(id)?.Members.Remove(id);
    }

    // The link from a frame's last widget back into the frame widget's result input closes the loop by design: the
    // engine runs the frame as one block, so it isn't a cycle (R2.17).
    private bool IsLoopBack(PortAddress from, PortAddress to) =>
        FrameOf(to.WidgetId) is { } frame
        && Find(to.WidgetId)?.Descriptor?.Frame?.ResultInput == to.PortId
        && frame.Members.Contains(from.WidgetId);

    private string NewFrameId()
    {
        for (var i = 1; ; i++)
        {
            var id = $"frame-{i}";
            if (!_frames.Exists(frame => frame.Id == id))
            {
                return id;
            }
        }
    }
}

/// <summary>A frame on the canvas: the box of a frame widget such as For Each, and the widgets inside it.</summary>
/// <param name="id">The frame id.</param>
/// <param name="owner">The frame widget's id.</param>
public sealed class EditorFrame(string id, string owner)
{
    /// <summary>The frame id.</summary>
    public string Id { get; } = id;

    /// <summary>The frame widget's id.</summary>
    public string Owner { get; } = owner;

    /// <summary>The left edge on the canvas.</summary>
    public double X { get; set; }

    /// <summary>The top edge on the canvas.</summary>
    public double Y { get; set; }

    /// <summary>The width, in canvas pixels.</summary>
    public double Width { get; set; }

    /// <summary>The height, in canvas pixels.</summary>
    public double Height { get; set; }

    /// <summary>The ids of the widgets inside, in order.</summary>
    public List<string> Members { get; init; } = [];

    /// <summary>Returns whether a canvas point lies inside the frame.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    /// <returns><see langword="true"/> when it is inside.</returns>
    public bool Contains(double x, double y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}
