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
    public LoopRoute? LoopClosedBy(PortAddress from, PortAddress to) =>
        from.WidgetId == to.WidgetId || IsLoopBack(from, to) ? null : Route(to.WidgetId, from.WidgetId, Flow(), within: null);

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
            yield return LoopIssue.Of(route.Widgets.Append(route.Widgets[0]).Select(id => Find(id)?.DisplayName ?? id));
        }
    }

    // Strips the widgets nothing (left) feeds and those that feed nothing (left) until none goes: what stays is on a
    // loop or between two. The common case, no loop, ends there in one pass over the links.
    private LoopMarks FindLoops()
    {
        // One pass over the links builds what every search below walks, so a large workflow stays quick (security review, M16).
        var flow = Flow();
        var links = flow.SelectMany(group => group).ToList();
        var order = _nodes.Select((node, index) => (node.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
        var left = _nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        for (var stripped = true; stripped && left.Count > 0;)
        {
            var inside = links.Where(link => left.Contains(link.From.WidgetId) && left.Contains(link.To.WidgetId)).ToList();
            var fed = inside.Select(link => link.To.WidgetId).ToHashSet(StringComparer.Ordinal);
            var feeding = inside.Select(link => link.From.WidgetId).ToHashSet(StringComparer.Ordinal);
            stripped = left.RemoveWhere(id => !fed.Contains(id) || !feeding.Contains(id)) > 0;
        }

        if (left.Count == 0)
        {
            return LoopMarks.None;
        }

        var routes = new Dictionary<string, LoopRoute>(StringComparer.Ordinal);
        var marked = new HashSet<EditorLink>();
        foreach (var link in links.Where(link => left.Contains(link.From.WidgetId) && left.Contains(link.To.WidgetId)))
        {
            if (Route(link.To.WidgetId, link.From.WidgetId, flow, left) is not { } back)
            {
                continue;
            }

            marked.Add(link);
            var loop = FromFirst(order, new LoopRoute([link.From.WidgetId, .. back.Widgets.Take(back.Widgets.Count - 1)], [link, .. back.Links]));
            foreach (var id in loop.Widgets)
            {
                // A widget on several loops shows the shortest, so the widgets of one loop say the same thing.
                if (!routes.TryGetValue(id, out var known) || loop.Widgets.Count < known.Widgets.Count)
                {
                    routes[id] = loop;
                }
            }
        }

        return new LoopMarks(routes, marked);
    }

    // The same loop reads the same from each of its widgets: it starts at the one first on the canvas.
    private static LoopRoute FromFirst(Dictionary<string, int> order, LoopRoute loop)
    {
        var first = Enumerable.Range(0, loop.Widgets.Count).MinBy(index => order.GetValueOrDefault(loop.Widgets[index], int.MaxValue));
        return new LoopRoute(
            [.. loop.Widgets.Skip(first), .. loop.Widgets.Take(first)],
            [.. loop.Links.Skip(first), .. loop.Links.Take(first)]);
    }

    // The links data flows along, by the widget they leave: a frame's link back into its owner is left out (R2.17).
    private ILookup<string, EditorLink> Flow() =>
        _links.Where(link => !IsLoopBack(link.From, link.To)).ToLookup(link => link.From.WidgetId, StringComparer.Ordinal);

    // The shortest way along the links from one widget to another, breadth first; widgets outside "within" are left out.
    private static LoopRoute? Route(string start, string goal, ILookup<string, EditorLink> flow, HashSet<string>? within)
    {
        var cameBy = new Dictionary<string, EditorLink?>(StringComparer.Ordinal) { [start] = null };
        var pending = new Queue<string>([start]);
        while (pending.TryDequeue(out var current))
        {
            if (current == goal)
            {
                var widgets = new List<string> { goal };
                var links = new List<EditorLink>();
                for (var link = cameBy[goal]; link is not null; link = cameBy[link.From.WidgetId])
                {
                    links.Insert(0, link);
                    widgets.Insert(0, link.From.WidgetId);
                }

                return new LoopRoute(widgets, links);
            }

            foreach (var link in flow[current])
            {
                if ((within is null || within.Contains(link.To.WidgetId)) && cameBy.TryAdd(link.To.WidgetId, link))
                {
                    pending.Enqueue(link.To.WidgetId);
                }
            }
        }

        return null;
    }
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
