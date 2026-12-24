using NeuRail.Core.Model;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>A frame of a workflow whose owner and members were found (DEC-074).</summary>
/// <param name="frame">The frame from the workflow.</param>
/// <param name="owner">The widget that owns and runs it.</param>
/// <param name="contract">The owner as a frame widget.</param>
internal sealed class FrameInfo(Frame frame, AnalyzedWidget owner, IFrameWidget contract)
{
    /// <summary>The frame's position in the workflow's frame list, for issue paths.</summary>
    public int Index { get; init; }

    /// <summary>The frame's id.</summary>
    public string Id => Model.Id;

    /// <summary>The frame from the workflow.</summary>
    public Frame Model { get; } = frame;

    /// <summary>The widget that owns and runs the frame.</summary>
    public AnalyzedWidget Owner { get; } = owner;

    /// <summary>The owner as a frame widget.</summary>
    public IFrameWidget Contract { get; } = contract;

    /// <summary>The widgets inside the frame, in workflow order.</summary>
    public List<AnalyzedWidget> Members { get; } = [];

    /// <summary>The members in run order for one item; members in a cycle are missing (and FCH4005 is reported).</summary>
    public IReadOnlyList<AnalyzedWidget> Order { get; set; } = [];

    /// <summary>Whether the owner calls the members one at a time from inside its own step (DEC-145), instead of all of them running once per item.</summary>
    public bool CallsHelpers => Contract is ICallingFrameWidget;

    /// <summary>The members the owner has called in this run, when it <see cref="CallsHelpers"/>.</summary>
    public HashSet<AnalyzedWidget> Called { get; } = [];

    /// <summary>Whether a widget is inside the frame.</summary>
    /// <param name="widget">The widget.</param>
    /// <returns><see langword="true"/> for a member.</returns>
    public bool Contains(AnalyzedWidget widget) => ReferenceEquals(widget.Frame, this);

    /// <summary>Whether a link is one of the frame's own: from the owner's item output to a member, between members, or from a member back into the owner's result input.</summary>
    /// <param name="link">The link.</param>
    /// <returns><see langword="true"/> for an inner link.</returns>
    public bool IsInner(ResolvedLink link) =>
        (Contains(link.From) || link.From == Owner) && (Contains(link.To) || link.To == Owner) && !(link.From == Owner && link.To == Owner);
}
