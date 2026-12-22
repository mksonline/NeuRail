namespace NeuRail.Web.Client.Ontologies;

/// <summary>A way to go with an arrow key.</summary>
public enum GraphDirection
{
    /// <summary>Left.</summary>
    Left,

    /// <summary>Right.</summary>
    Right,

    /// <summary>Up.</summary>
    Up,

    /// <summary>Down.</summary>
    Down,
}

/// <summary>Where an arrow key goes from a circle: the nearest circle that way, one it is linked to first when two are about as near.</summary>
public static class GraphNavigation
{
    // How much nearer a linked circle counts.
    private const double LinkedFactor = 0.7;

    /// <summary>The circle an arrow key goes to.</summary>
    /// <param name="nodes">The circles.</param>
    /// <param name="edges">The arrows.</param>
    /// <param name="from">The circle with the focus.</param>
    /// <param name="direction">The key.</param>
    /// <returns>The thing, or <see langword="null"/> when there is none that way.</returns>
    public static string? Next(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphEdge> edges, string from, GraphDirection direction)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        if (nodes.FirstOrDefault(node => node.Thing == from) is not { } start)
        {
            return null;
        }

        var linked = edges.Where(edge => edge.Thing == from || edge.Target == from).Select(edge => edge.Thing == from ? edge.Target : edge.Thing).ToHashSet(StringComparer.Ordinal);
        return nodes.Where(node => node.Thing != from)
            .Select(node =>
            {
                var (dx, dy) = (node.X - start.X, node.Y - start.Y);
                var (along, across) = direction switch
                {
                    GraphDirection.Left => (-dx, dy),
                    GraphDirection.Right => (dx, dy),
                    GraphDirection.Up => (-dy, dx),
                    _ => (dy, dx),
                };
                return (node.Thing, along, distance: (along + (2 * Math.Abs(across))) * (linked.Contains(node.Thing) ? LinkedFactor : 1));
            })
            .Where(each => each.along > 0)
            .OrderBy(each => each.distance)
            .Select(each => each.Thing)
            .FirstOrDefault();
    }
}
