using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>Where a card sits on the map.</summary>
/// <param name="Thing">The thing.</param>
/// <param name="X">Left edge, in pixels.</param>
/// <param name="Y">Top edge, in pixels.</param>
/// <param name="Source">The source it lives in, or <see langword="null"/>.</param>
/// <param name="Hue">The source's hue, for its chip.</param>
public sealed record MapCard(string Thing, double X, double Y, string? Source, int Hue)
{
    /// <summary>A card's width.</summary>
    public const double Width = 248;

    /// <summary>A card's height.</summary>
    public const double Height = 196;

    /// <summary>Whether a point is on the card.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    /// <returns><see langword="true"/> when inside.</returns>
    public bool Contains(double x, double y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

/// <summary>A link's curve and where its label sits.</summary>
/// <param name="Link">The link.</param>
/// <param name="Path">The SVG path.</param>
/// <param name="LabelX">The label's centre x.</param>
/// <param name="LabelY">The label's centre y.</param>
public sealed record MapCurve(MapLink Link, string Path, double LabelX, double LabelY);

/// <summary>
/// Lays the map out (spec §6): one column per source, in the order sources first appear, things without a source last;
/// links as soft curves between card edges. Pure arithmetic, so the map renders without measuring the page.
/// </summary>
public static class MapLayout
{
    /// <summary>The gap around and between cards.</summary>
    public const double Gap = 48;

    /// <summary>Lays out the cards.</summary>
    /// <param name="document">The ontology.</param>
    /// <returns>The cards in the document's order.</returns>
    public static IReadOnlyList<MapCard> Cards(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sources = document.Classes.Values.Select(thing => thing.Annotation(OntologyAnnotations.Source)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rows = new int[sources.Count];
        var cards = new List<MapCard>();
        foreach (var (name, thing) in document.Classes)
        {
            var source = thing.Annotation(OntologyAnnotations.Source);
            var column = sources.FindIndex(each => string.Equals(each, source, StringComparison.OrdinalIgnoreCase));
            cards.Add(new MapCard(name, Gap + (column * (MapCard.Width + (Gap * 2))), Gap + (rows[column]++ * (MapCard.Height + Gap)), source, Hue(source)));
        }

        return cards;
    }

    /// <summary>The curves of the links between cards that are on the map.</summary>
    /// <param name="links">The links.</param>
    /// <param name="cards">The cards.</param>
    /// <returns>One curve per link whose ends both have a card.</returns>
    public static IReadOnlyList<MapCurve> Curves(IReadOnlyList<MapLink> links, IReadOnlyList<MapCard> cards)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(cards);
        var byName = cards.ToDictionary(card => card.Thing, StringComparer.Ordinal);
        return [.. links.Where(link => byName.ContainsKey(link.Thing) && byName.ContainsKey(link.Target)).Select(link => Curve(link, byName[link.Thing], byName[link.Target]))];
    }

    /// <summary>The curve from a point to a card, for the line that follows the pointer while drawing.</summary>
    /// <param name="fromX">Start x.</param>
    /// <param name="fromY">Start y.</param>
    /// <param name="toX">End x.</param>
    /// <param name="toY">End y.</param>
    /// <returns>The SVG path.</returns>
    public static string Path(double fromX, double fromY, double toX, double toY)
    {
        var bend = Math.Max(60, Math.Abs(toX - fromX) / 2);
        var direction = toX >= fromX ? 1 : -1;
        return Svg(fromX, fromY, fromX + (bend * direction), fromY, toX - (bend * direction), toY, toX, toY);
    }

    /// <summary>The map's size.</summary>
    /// <param name="cards">The cards.</param>
    /// <returns>Width and height in pixels.</returns>
    public static (double Width, double Height) Size(IReadOnlyList<MapCard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Count == 0
            ? (640, 320)
            : (cards.Max(card => card.X) + MapCard.Width + Gap, cards.Max(card => card.Y) + MapCard.Height + Gap);
    }

    // A stable hue per source, spaced around the wheel: string hash codes change per process, so this sums the letters.
    private static int Hue(string? source) => source is null ? 220 : source.ToUpperInvariant().Sum(letter => letter) % 12 * 30;

    private static MapCurve Curve(MapLink link, MapCard from, MapCard to)
    {
        double x0, y0, x1, y1, c0, c1;
        var fy = from.Y + (MapCard.Height / 2);
        var ty = to.Y + (MapCard.Height / 2);
        if (Math.Abs(from.X - to.X) < 1)
        {
            // Same column: out of the right edge and back in, bowing away from the cards.
            x0 = from.X + MapCard.Width;
            x1 = to.X + MapCard.Width;
            (y0, y1) = (fy, ty);
            c0 = x0 + 90;
            c1 = x1 + 90;
        }
        else if (to.X > from.X)
        {
            (x0, y0, x1, y1) = (from.X + MapCard.Width, fy, to.X, ty);
            c0 = x0 + ((x1 - x0) / 2);
            c1 = x1 - ((x1 - x0) / 2);
        }
        else
        {
            (x0, y0, x1, y1) = (from.X, fy, to.X + MapCard.Width, ty);
            c0 = x0 - ((x0 - x1) / 2);
            c1 = x1 + ((x0 - x1) / 2);
        }

        if (ReferenceEquals(from, to))
        {
            // A thing linked to itself: a loop on its right.
            (x0, y0, x1, y1) = (from.X + MapCard.Width, fy - 30, from.X + MapCard.Width, fy + 30);
            c0 = c1 = x0 + 80;
        }

        // The label sits at the curve's middle (t = 0.5).
        var lx = (x0 + (3 * c0) + (3 * c1) + x1) / 8;
        var ly = (y0 + (3 * y0) + (3 * y1) + y1) / 8;
        return new MapCurve(link, Svg(x0, y0, c0, y0, c1, y1, x1, y1), lx, ly);
    }

    private static string Svg(double x0, double y0, double c0x, double c0y, double c1x, double c1y, double x1, double y1) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"M {x0:0.#} {y0:0.#} C {c0x:0.#} {c0y:0.#}, {c1x:0.#} {c1y:0.#}, {x1:0.#} {y1:0.#}");
}
