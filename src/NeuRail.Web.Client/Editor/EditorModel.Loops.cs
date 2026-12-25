using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// Loops among the links (R4.16, AR-F7): the route a refused link would close, and the loops a workflow already holds,
/// such as one that came in through a template or a file. A frame's link back into its owner's result input is no loop
/// (R2.17).
/// </summary>
public sealed partial class EditorModel
{
    /// <summary>What to do about a loop: the advice of the refused link, of the card's issue and of the server's FCH4005.</summary>
    public const string LoopAdvice = LoopIssue.FrameAdvice;

    private LoopMarks? _loops;
    private int _loopsAt = -1;

    /// <summary>
    /// The route a link from one widget to another would close: the widgets from the link's target along the existing
    /// links back to its source, with those links.
    /// </summary>
    /// <param name="from">The output port the link would start at.</param>
    /// <param name="to">The input port it would end at.</param>
    /// <returns>The route, or <see langword="null"/> when the link closes no loop.</returns>
    public LoopRoute? LoopClosedBy(PortAddress from, PortAddress to)
    {
        // Out of a frame there is one way, its owner's result input (R2.17). Into another input the frame's widgets would
        // feed what starts them, so here the frame is looked into instead of counting as one block.
        var into = _frames.Find(frame => frame.Owner == to.WidgetId && frame.Members.Contains(from.WidgetId));
        if (from.WidgetId == to.WidgetId || (into is not null && Find(to.WidgetId)?.Descriptor?.Frame?.ResultInput == to.PortId))
        {
            return null;
        }

        return Search(opened: into).ClosedBy(from.WidgetId, to.WidgetId) is { } way ? Route(way) : null;
    }

    /// <summary>The loops the workflow holds now: every widget and link on one, and one route per widget.</summary>
    /// <returns>The marks; empty for a workflow without loops.</returns>
    public LoopMarks Loops()
    {
        if (_loops is null || _loopsAt != Changes)
        {
            _loops = FindLoops();
            _loopsAt = Changes;
        }

        return _loops;
    }

    /// <summary>A route in words, by the widgets' labels: <c>A → B → A</c>.</summary>
    /// <param name="route">The route.</param>
    /// <param name="closed">Whether to end with the first widget again, as a loop does.</param>
    /// <returns>The text.</returns>
    public string Describe(LoopRoute route, bool closed = true)
    {
        ArgumentNullException.ThrowIfNull(route);
        var names = route.Widgets.Select(id => Find(id)?.DisplayName ?? id);
        return LoopIssue.RouteText(closed && route.Widgets.Count > 0 ? names.Append(Find(route.Widgets[0])?.DisplayName ?? route.Widgets[0]) : names);
    }

    private IEnumerable<ValidationIssue> LoopIssues(EditorNode node)
    {
        if (Loops().Routes.TryGetValue(node.Id, out var route))
        {
            // The server's words (LoopIssue), so its FCH4005 and the card's say the same thing.
            var link = route.Links.MinBy(link => _links.IndexOf(link))!;
            yield return LoopIssue.Of(route.Widgets.Append(route.Widgets[0]).Select(id => Find(id)?.DisplayName ?? id)) with
            {
                Target = new IssueTarget
                {
                    WidgetId = node.Id,
                    Port = link.To.WidgetId == node.Id ? link.To.PortId : null,
                    Link = new Link(link.From.ToString(), link.To.ToString()) { Name = link.Name },
                },
            };
        }
    }

    private LoopMarks FindLoops()
    {
        var (loops, links) = Search().All();
        return loops.Count == 0
            ? LoopMarks.None
            : new LoopMarks(loops.ToDictionary(pair => pair.Key, pair => Route(pair.Value), StringComparer.Ordinal), links.Select(index => _links[index]).ToHashSet());
    }

    // The server's search (WorkflowLoops, R7.13): a frame counts as one block, so a loop through one is found too.
    private WorkflowLoops Search(EditorFrame? opened = null) => new(
        _nodes.Select(node => node.Id),
        _links.Select(link => (link.From.WidgetId, link.To.WidgetId)),
        _frames.Where(frame => frame != opened).Select(frame => (frame.Owner, frame.Members.AsEnumerable())));

    private LoopRoute Route(WorkflowLoop loop) => new(loop.Widgets, [.. loop.Links.Select(index => _links[index])]);
}

/// <summary>A way along the links (R4.16): the widgets in the order data flows, and the links between them.</summary>
/// <param name="Widgets">The widgets' ids, in flow order.</param>
/// <param name="Links">The links, in flow order; for a loop the last one leads back to the first widget.</param>
public sealed record LoopRoute(IReadOnlyList<string> Widgets, IReadOnlyList<EditorLink> Links);

/// <summary>The loops of a workflow (R4.16): what the canvas marks in error until they are fixed.</summary>
/// <param name="Routes">For each widget on a loop, the shortest loop through it, starting at its first widget on the canvas.</param>
/// <param name="Links">Every link on a loop.</param>
public sealed record LoopMarks(IReadOnlyDictionary<string, LoopRoute> Routes, IReadOnlySet<EditorLink> Links)
{
    /// <summary>No loops.</summary>
    public static LoopMarks None { get; } = new(new Dictionary<string, LoopRoute>(), new HashSet<EditorLink>());
}
