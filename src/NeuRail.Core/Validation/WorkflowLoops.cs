namespace NeuRail.Core.Validation;

/// <summary>
/// Finds the loops among a workflow's links (FCH4005, R7.13, DEC-146), for the canvas and for the server's check. A frame
/// counts as one block, its owner: a link from a member to its owner, or back, is how a frame works and no loop, while
/// links between two members can form one inside the frame.
/// </summary>
public sealed class WorkflowLoops
{
    private readonly List<string> _widgets;
    private readonly Dictionary<string, int> _order;
    private readonly Dictionary<string, string> _ownerOf = new(StringComparer.Ordinal);
    private readonly List<Edge> _edges = [];
    private readonly ILookup<string, Edge> _out;
    private readonly ILookup<string, Edge> _in;

    /// <summary>Prepares the search: one pass over the widgets, the frames and the links.</summary>
    /// <param name="widgets">The widgets' ids, in the workflow's order.</param>
    /// <param name="links">The links, by the widgets they join; a loop names them by their place in this list.</param>
    /// <param name="frames">The frames: each owner's id with its members' ids.</param>
    public WorkflowLoops(IEnumerable<string> widgets, IEnumerable<(string From, string To)> links, IEnumerable<(string Owner, IEnumerable<string> Members)> frames)
    {
        ArgumentNullException.ThrowIfNull(widgets);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(frames);
        _widgets = [.. widgets.Distinct(StringComparer.Ordinal)];
        _order = _widgets.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        foreach (var (owner, members) in frames)
        {
            foreach (var member in members.Where(member => member != owner))
            {
                _ownerOf.TryAdd(member, owner);
            }
        }

        // Frames don't nest: the frame of a widget inside another frame doesn't count.
        foreach (var member in _ownerOf.Where(pair => _ownerOf.ContainsKey(pair.Value)).Select(pair => pair.Key).ToList())
        {
            _ownerOf.Remove(member);
        }

        var index = 0;
        foreach (var (from, to) in links)
        {
            if (Between(from, to) is { } ends)
            {
                _edges.Add(new Edge(index, ends.From, ends.To));
            }

            index++;
        }

        _out = _edges.ToLookup(edge => edge.From, StringComparer.Ordinal);
        _in = _edges.ToLookup(edge => edge.To, StringComparer.Ordinal);
    }

    /// <summary>The loop to report first: outside every frame, then inside each.</summary>
    /// <returns>At most one loop outside the frames and one per frame, each starting at its first widget in the workflow.</returns>
    public IReadOnlyList<WorkflowLoop> First()
    {
        var loops = new List<WorkflowLoop>();
        foreach (var scope in OnOrAfter().GroupBy(id => _ownerOf.GetValueOrDefault(id)).OrderBy(group => group.Key is null ? -1 : _order.GetValueOrDefault(group.Key)))
        {
            // Each widget left waits for another one left, so walking against the links must come back to one visited.
            var left = scope.ToHashSet(StringComparer.Ordinal);
            var walk = new List<string>();
            var links = new List<int>();
            var visited = new Dictionary<string, int>(StringComparer.Ordinal);
            var current = scope.MinBy(id => _order[id])!;
            int start;
            while (!visited.TryGetValue(current, out start))
            {
                visited.Add(current, walk.Count);
                walk.Add(current);
                var upstream = _in[current].First(edge => left.Contains(edge.From));
                links.Add(upstream.Index);
                current = upstream.From;
            }

            // walk[i] is fed by links[i] from walk[i + 1]: turned round, both follow the data.
            var (widgets, along) = (walk[start..], links[start..]);
            widgets.Reverse();
            along.Reverse();
            along = [.. along.Skip(1), along[0]];
            loops.Add(FromFirst(new WorkflowLoop(widgets, along)));
        }

        return loops;
    }

    /// <summary>Every widget that is on a loop, with the shortest loop through it, and every link on one.</summary>
    /// <returns>The loops by widget, and the links by their place in the list; both empty without loops.</returns>
    public (IReadOnlyDictionary<string, WorkflowLoop> Loops, IReadOnlySet<int> Links) All()
    {
        var loops = new Dictionary<string, WorkflowLoop>(StringComparer.Ordinal);
        var links = new HashSet<int>();
        var left = OnOrAfter().ToHashSet(StringComparer.Ordinal);
        foreach (var edge in _edges.Where(edge => left.Contains(edge.From) && left.Contains(edge.To)))
        {
            if (Route(edge.To, edge.From, left) is not { } back)
            {
                continue;
            }

            links.Add(edge.Index);
            var loop = FromFirst(new WorkflowLoop([edge.From, .. back.Widgets.SkipLast(1)], [edge.Index, .. back.Links]));
            foreach (var id in loop.Widgets)
            {
                // A widget on several loops shows the shortest, so the widgets of one loop say the same thing.
                if (!loops.TryGetValue(id, out var known) || loop.Widgets.Count < known.Widgets.Count)
                {
                    loops[id] = loop;
                }
            }
        }

        return (loops, links);
    }

    /// <summary>The way a new link would close: from the widget it goes into, along the links, to the one it comes from.</summary>
    /// <param name="from">The widget the link would come from.</param>
    /// <param name="to">The widget it would go into.</param>
    /// <returns>The way, ending at <paramref name="from"/> or its frame's owner; <see langword="null"/> when the link closes no loop.</returns>
    public WorkflowLoop? ClosedBy(string from, string to) => Between(from, to) is { } ends ? Route(ends.To, ends.From, within: null) : null;

    // The two blocks a link joins; none for a link that is the frame's own way in or out.
    private (string From, string To)? Between(string from, string to)
    {
        var (fromOwner, toOwner) = (_ownerOf.GetValueOrDefault(from), _ownerOf.GetValueOrDefault(to));
        if (!_order.ContainsKey(from) || !_order.ContainsKey(to) || (fromOwner is not null && fromOwner == to) || (toOwner is not null && toOwner == from))
        {
            return null;
        }

        return fromOwner is not null && fromOwner == toOwner ? (from, to) : (fromOwner ?? from, toOwner ?? to);
    }

    // The widgets on a loop or fed by one: those that stay when the widgets nothing left feeds are taken away, one by one.
    private IEnumerable<string> OnOrAfter()
    {
        var waitingFor = _widgets.ToDictionary(id => id, id => _in[id].Count(), StringComparer.Ordinal);
        var ready = new Queue<string>(_widgets.Where(id => waitingFor[id] == 0));
        while (ready.TryDequeue(out var id))
        {
            foreach (var edge in _out[id])
            {
                if (--waitingFor[edge.To] == 0)
                {
                    ready.Enqueue(edge.To);
                }
            }
        }

        return _widgets.Where(id => waitingFor[id] > 0);
    }

    // The shortest way along the links from one widget to another, breadth first; widgets outside "within" are left out.
    private WorkflowLoop? Route(string start, string goal, HashSet<string>? within)
    {
        var cameBy = new Dictionary<string, Edge?>(StringComparer.Ordinal) { [start] = null };
        var pending = new Queue<string>([start]);
        while (pending.TryDequeue(out var current))
        {
            if (current == goal)
            {
                var widgets = new List<string> { goal };
                var links = new List<int>();
                for (var edge = cameBy[goal]; edge is { } step; edge = cameBy[step.From])
                {
                    links.Insert(0, step.Index);
                    widgets.Insert(0, step.From);
                }

                return new WorkflowLoop(widgets, links);
            }

            foreach (var edge in _out[current])
            {
                if ((within is null || within.Contains(edge.To)) && cameBy.TryAdd(edge.To, edge))
                {
                    pending.Enqueue(edge.To);
                }
            }
        }

        return null;
    }

    // The same loop reads the same from each of its widgets: it starts at the one first in the workflow.
    private WorkflowLoop FromFirst(WorkflowLoop loop)
    {
        var first = Enumerable.Range(0, loop.Widgets.Count).MinBy(index => _order[loop.Widgets[index]]);
        return new WorkflowLoop(
            [.. loop.Widgets.Skip(first), .. loop.Widgets.Take(first)],
            [.. loop.Links.Skip(first), .. loop.Links.Take(first)]);
    }

    private readonly record struct Edge(int Index, string From, string To);
}

/// <summary>A loop, or a way that a link would close (<see cref="WorkflowLoops"/>).</summary>
/// <param name="Widgets">The widgets' ids in the order data flows, each once; a frame stands as its owner.</param>
/// <param name="Links">The links between them, by their place in the workflow; a loop's last one leads back to the first widget.</param>
public sealed record WorkflowLoop(IReadOnlyList<string> Widgets, IReadOnlyList<int> Links);
