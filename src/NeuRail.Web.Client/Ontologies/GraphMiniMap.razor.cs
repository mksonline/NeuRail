using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>The small map of a large graph. It is for the pointer only: find and the arrow keys do the same from the keyboard.</summary>
public sealed partial class GraphMiniMap
{
    private const int MapWidth = 200;
    private const int MapHeight = 130;
    private const int Edge = 120;

    /// <summary>The graph.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyGraph Graph { get; set; } = default!;

    /// <summary>Raised with the place someone clicked, in the graph's own numbers.</summary>
    [Parameter]
    public EventCallback<CanvasPoint> Picked { get; set; }

    private IEnumerable<(double X, double Y)> Places => Graph.Nodes.Where(node => Graph.Shows(node.Thing)).Select(node => (node.X, node.Y)).Concat(Graph.Tiles.Select(tile => (tile.X, tile.Y)));

    private double Left => Places.Min(at => at.X) - Edge;

    private double Top => Places.Min(at => at.Y) - Edge;

    private double Width => Places.Max(at => at.X) + Edge - Left;

    private double Height => Places.Max(at => at.Y) + Edge - Top;

    // How much of the graph one pixel of the map is.
    private double Unit => Math.Max(Width / MapWidth, Height / MapHeight);

    private string Box => $"{Number(Left)} {Number(Top)} {Number(Width)} {Number(Height)}";

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private Task PickAsync(MouseEventArgs args) => Picked.InvokeAsync(new CanvasPoint(
        Left + (Width / 2) + ((args.OffsetX - (MapWidth / 2.0)) * Unit),
        Top + (Height / 2) + ((args.OffsetY - (MapHeight / 2.0)) * Unit)));
}
