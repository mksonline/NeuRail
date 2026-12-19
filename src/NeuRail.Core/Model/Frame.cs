namespace NeuRail.Core.Model;

/// <summary>
/// A frame on the canvas (DEC-074): a box around widgets that its owner runs as a group, once per item, as For Each
/// does. The owner sits outside the frame; the member widgets sit inside it. A widget belongs to at most one frame, and
/// frames don't nest.
/// </summary>
public sealed record Frame
{
    /// <summary>The frame id, unique among the workflow's frames (lowercase letters, digits and <c>-</c>, 1 to 64 characters).</summary>
    public required string Id { get; init; }

    /// <summary>The id of the widget that owns the frame and runs it, such as a For Each.</summary>
    public required string Owner { get; init; }

    /// <summary>The frame's top-left corner on the canvas.</summary>
    public required Position Position { get; init; }

    /// <summary>The frame's width and height on the canvas.</summary>
    public required CanvasSize Size { get; init; }

    /// <summary>The ids of the widgets inside the frame, in any order.</summary>
    public IReadOnlyList<string> Widgets { get; init; } = [];
}
