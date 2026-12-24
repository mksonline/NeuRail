using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The first layout (spec §6.9): a box per source from left to right, in each box the things in layers so that arrows mostly
/// point right, things without data in a row below, everything on the canvas's grid. A thing with a saved place keeps it; a
/// new one lands beside what it is linked to. Pure: the same document and picture give the same places.
/// </summary>
public static class GraphLayout
{
    /// <summary>The grid, as on the workflow canvas.</summary>
    public const int Grid = 24;

    /// <summary>From one layer to the next.</summary>
    public const double LayerGap = 312;

    /// <summary>From one row to the next.</summary>
    public const double RowGap = 192;

    /// <summary>Between two boxes.</summary>
    public const int BoxGap = 96;

    /// <summary>From the outermost circles' centres to their box's left, right and lower edge.</summary>
    public const double BoxEdge = 96;

    /// <summary>From the topmost circles' centres to their box's upper edge, with room for its label and a loop.</summary>
    public const int BoxTop = 168;

    // A taller layer goes on in the next column, so forty unlinked tables don't make one tall line.
    private const int MaxRows = 8;

    // A longer chain of layers goes on below, and boxes fill rows about as wide as a screen, so Fit has something to show.
    private const int MaxColumns = 6;
    private const double Aspect = 1.6;

    // Of a thing's home: enough that two of an ontology's 500 things never share one.
    private const int HashLength = 12;

    // How far around a linked thing a free place is looked for, in layers and rows.
    private const int Reach = 12;

    /// <summary>Gives every thing a place and a colour.</summary>
    /// <param name="document">The document.</param>
    /// <param name="saved">The saved picture; its places and colours are kept.</param>
    /// <returns>The picture with a place for every thing of the document, and for no other.</returns>
    public static OntologyLayout Arrange(OntologyDocument document, OntologyLayout saved)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(saved);
        var layout = Found(document, saved).Pruned(document);
        var missing = document.Classes.Keys.Where(thing => !layout.Things.ContainsKey(thing)).ToList();
        if (missing.Count == 0)
        {
            return Stamped(document, layout);
        }

        var links = OntologyMapEdits.Links(document);
        var places = layout.Things.Count == 0 ? Fresh(document, links) : Beside(document, links, layout, missing);
        return Stamped(document, missing.Aggregate(layout, (so, thing) => so.With(thing, new ThingPlace(places[thing].X, places[thing].Y, so.Things.Count % ThingColours.Count))));
    }

    /// <summary>Where a thing lives, its table and the column it is made from, as a short hash that no renaming changes.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="thing">The thing.</param>
    /// <returns>The hash, or <see langword="null"/> when it says no table.</returns>
    public static string? Of(OntologyDocument document, string thing)
    {
        ArgumentNullException.ThrowIfNull(document);
        return OntologyTableKey.Of(document, thing) is { } home
            ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { home.Source, home.Table, home.Sheet, document.ValuesOf(thing)?.ToUpperInvariant() }))))[..HashLength]
            : null;
    }

    // A thing is found by its name while what it reads still fits, else by what it reads, when that says just one.
    private static OntologyLayout Found(OntologyDocument document, OntologyLayout saved)
    {
        var homes = document.Classes.Keys.Select(thing => (Thing: thing, Of: Of(document, thing))).Where(each => each.Of is not null
            && !(saved.Things.TryGetValue(each.Thing, out var place) && (place.Of is null || place.Of == each.Of))).ToLookup(each => each.Of!, each => each.Thing, StringComparer.Ordinal);
        if (homes.Count == 0)
        {
            return saved;
        }

        var kept = document.Classes.Keys.Where(thing => saved.Things.TryGetValue(thing, out var place) && (place.Of is null || place.Of == Of(document, thing))).ToHashSet(StringComparer.Ordinal);
        var free = saved.Things.Where(pair => pair.Value.Of is not null && !kept.Contains(pair.Key)).ToLookup(pair => pair.Value.Of!, pair => pair.Value, StringComparer.Ordinal);
        return homes.Where(home => home.Count() == 1 && free[home.Key].Count() == 1).Aggregate(saved, (so, home) => so.With(home.Single(), free[home.Key].Single()));
    }

    private static OntologyLayout Stamped(OntologyDocument document, OntologyLayout layout) => layout.Things
        .Select(pair => (pair.Key, pair.Value, Of: Of(document, pair.Key))).Where(each => each.Value.Of != each.Of)
        .Aggregate(layout, (so, each) => so.With(each.Key, each.Value with { Of = each.Of }));

    private static string? SourceOf(OntologyDocument document, string thing) =>
        document.Classes[thing].Annotation(OntologyAnnotations.Source) is { } source && !string.IsNullOrWhiteSpace(source) ? source.ToUpperInvariant() : null;

    private static Dictionary<string, (double X, double Y)> Fresh(OntologyDocument document, IReadOnlyList<MapLink> links)
    {
        var places = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        var boxes = document.Classes.Keys.Where(thing => SourceOf(document, thing) is not null).GroupBy(thing => SourceOf(document, thing))
            .Select(box => Inside(Layers(document, [.. box], links))).ToList();
        var width = Math.Max(Math.Sqrt(boxes.Sum(box => (box.Width + BoxGap) * (box.Height + BoxGap)) * Aspect), boxes.Select(box => box.Width).DefaultIfEmpty(0).Max());
        double left = 0;
        double top = 0;
        double bottom = 0;
        foreach (var box in boxes)
        {
            if (left > 0 && left + box.Width > width)
            {
                (left, top) = (0, bottom + BoxGap);
            }

            foreach (var (thing, x, y) in box.Things)
            {
                places[thing] = (left + x, top + y);
            }

            left += box.Width + BoxGap;
            bottom = Math.Max(bottom, top + box.Height);
        }

        var blank = document.Classes.Keys.Where(thing => SourceOf(document, thing) is null).ToList();
        var perRow = Math.Max(MaxRows, (int)Math.Ceiling(Math.Sqrt(blank.Count)));
        for (var i = 0; i < blank.Count; i++)
        {
            var (row, column) = Math.DivRem(i, perRow);
            places[blank[i]] = (BoxEdge + (column * LayerGap), bottom + BoxTop + (row * RowGap));
        }

        return places;
    }

    // One box's things, from its upper left corner: its layers as columns, which fold into a new band after six.
    private static (List<(string Thing, double X, double Y)> Things, double Width, double Height) Inside(List<List<string>> layers)
    {
        var columns = layers.SelectMany(layer => layer.Chunk(MaxRows)).ToList();
        var things = new List<(string Thing, double X, double Y)>();
        double top = BoxTop;
        double last = top;
        foreach (var band in columns.Chunk(MaxColumns))
        {
            for (var column = 0; column < band.Length; column++)
            {
                for (var row = 0; row < band[column].Length; row++)
                {
                    last = Math.Max(last, top + (row * RowGap));
                    things.Add((band[column][row], BoxEdge + (column * LayerGap), top + (row * RowGap)));
                }
            }

            top = last + RowGap;
        }

        return (things, (2 * BoxEdge) + ((Math.Min(columns.Count, MaxColumns) - 1) * LayerGap), last + BoxEdge);
    }

    // A thing goes one layer after the things that link to it, and one made from a column after the thing whose rows hold it.
    // Loops, and the links that close a circle, don't count. Within a layer, things follow the row of what links to them.
    private static List<List<string>> Layers(OntologyDocument document, IReadOnlyList<string> things, IReadOnlyList<MapLink> links)
    {
        var inside = things.ToHashSet(StringComparer.Ordinal);
        var before = things.ToDictionary(thing => thing, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var link in links.Where(link => link.Thing != link.Target && inside.Contains(link.Thing) && inside.Contains(link.Target)))
        {
            before[link.Target].Add(link.Thing);
        }

        var rows = things.Where(thing => document.ValuesOf(thing) is null).ToLookup(thing => document.Classes[thing].Annotation(OntologyAnnotations.Table), StringComparer.OrdinalIgnoreCase);
        foreach (var made in things.Where(thing => document.ValuesOf(thing) is not null))
        {
            before[made].AddRange(rows[document.Classes[made].Annotation(OntologyAnnotations.Table)]);
        }

        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var thing in things)
        {
            Depth(thing, before, depth);
        }

        var layers = new List<List<string>>();
        var row = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var layer in things.GroupBy(thing => depth[thing]).OrderBy(group => group.Key))
        {
            var ordered = layer.OrderBy(thing => before[thing].Where(row.ContainsKey).Select(parent => row[parent]).DefaultIfEmpty(double.MaxValue).Average()).ToList();
            for (var i = 0; i < ordered.Count; i++)
            {
                row[ordered[i]] = i;
            }

            layers.Add(ordered);
        }

        return layers;
    }

    // The longest way to a thing. One still being worked out is on the way itself: that link closes a circle and is left out.
    private static int Depth(string thing, Dictionary<string, List<string>> before, Dictionary<string, int> depth)
    {
        const int Working = -1;
        if (depth.TryGetValue(thing, out var known))
        {
            return known;
        }

        depth[thing] = Working;
        var deepest = before[thing].Select(parent => Depth(parent, before, depth)).DefaultIfEmpty(Working).Max();
        return depth[thing] = deepest + 1;
    }

    // New things on a picture someone arranged: each takes the free place nearest to what it is linked to, else to a thing of
    // its source, else right of everything.
    private static Dictionary<string, (double X, double Y)> Beside(OntologyDocument document, IReadOnlyList<MapLink> links, OntologyLayout layout, List<string> missing)
    {
        var taken = layout.Things.ToDictionary(pair => pair.Key, pair => (pair.Value.X, pair.Value.Y), StringComparer.Ordinal);
        var near = links.SelectMany(link => new[] { (link.Thing, Other: link.Target), (Thing: link.Target, Other: link.Thing) }).ToLookup(each => each.Thing, each => each.Other, StringComparer.Ordinal);
        foreach (var thing in missing)
        {
            var source = SourceOf(document, thing);
            var anchor = near[thing].FirstOrDefault(taken.ContainsKey)
                ?? (source is null ? null : document.Classes.Keys.FirstOrDefault(other => taken.ContainsKey(other) && SourceOf(document, other) == source));
            taken[thing] = anchor is null
                ? (Snap(taken.Values.Max(place => place.X)) + LayerGap + BoxGap, Snap(taken.Values.Min(place => place.Y)))
                : Free(taken[anchor], taken.Values);
        }

        return taken;
    }

    /// <summary>The free place nearest to another, for something that isn't in the picture yet.</summary>
    /// <param name="anchor">The place to stay near.</param>
    /// <param name="taken">The places in use.</param>
    /// <returns>The place.</returns>
    internal static (double X, double Y) Free((double X, double Y) anchor, IReadOnlyCollection<(double X, double Y)> taken)
    {
        var (x, y) = (Snap(anchor.X), Snap(anchor.Y));
        for (var ring = 1; ring <= Reach; ring++)
        {
            // Right first, then below, above and left: arrows mostly point right.
            var found = Enumerable.Range(-ring, (2 * ring) + 1).SelectMany(dx => Enumerable.Range(-ring, (2 * ring) + 1).Select(dy => (dx, dy)))
                .Where(step => Math.Max(Math.Abs(step.dx), Math.Abs(step.dy)) == ring)
                .OrderBy(step => Math.Abs(step.dx) + Math.Abs(step.dy)).ThenByDescending(step => step.dx).ThenByDescending(step => step.dy)
                .Select(step => (X: x + (step.dx * LayerGap), Y: y + (step.dy * RowGap)))
                .Where(at => !taken.Any(other => Math.Abs(other.X - at.X) < LayerGap - Grid && Math.Abs(other.Y - at.Y) < RowGap - Grid))
                .Take(1).ToList();
            if (found is [var place])
            {
                return place;
            }
        }

        return (Snap(taken.Max(place => place.X)) + LayerGap, y);
    }

    private static double Snap(double at) => Math.Round(at / Grid) * Grid;
}
