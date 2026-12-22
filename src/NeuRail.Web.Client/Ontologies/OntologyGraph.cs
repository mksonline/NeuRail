using System.Globalization;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>How far along a part of the graph is: its line style, never a colour (spec §6.2).</summary>
public enum GraphState
{
    /// <summary>Confirmed: a solid line; Chat uses it.</summary>
    Confirmed,

    /// <summary>A draft in the document: dashed and grey; Chat ignores it.</summary>
    Draft,

    /// <summary>NeuRail's suggestion, not in the document: dashed in the accent colour with a "?".</summary>
    Suggested,
}

/// <summary>What an arrow stands for.</summary>
public enum GraphEdgeKind
{
    /// <summary>A link: a detail that points at a thing.</summary>
    Link,

    /// <summary>An <c>is_a</c>: the thing is a kind of the other.</summary>
    IsA,
}

/// <summary>A circle on the graph: a thing.</summary>
/// <param name="Thing">The thing.</param>
/// <param name="X">The circle's centre, from the left.</param>
/// <param name="Y">The circle's centre, from the top.</param>
/// <param name="Radius">52, 60 or 68: the more links, the larger.</param>
/// <param name="Colour">The colour's number, 0 to 7.</param>
/// <param name="Source">Where it lives, or <see langword="null"/>.</param>
/// <param name="State">Its state.</param>
/// <param name="Line">The quiet line under its name: "4 details", "values of Designation" or "no data yet".</param>
/// <param name="Locked">Whether a detail inside is Confidential.</param>
/// <param name="Problems">How many problems it has.</param>
/// <param name="Worst">The worst of them.</param>
public sealed record GraphNode(
    string Thing, double X, double Y, int Radius, int Colour, string? Source, GraphState State, string Line, bool Locked, int Problems, IssueSeverity? Worst)
{
    /// <summary>How many arrows touch it.</summary>
    public int Links { get; init; }

    /// <summary>The circle as a sentence, for a screen reader: "Employee, confirmed thing, 4 details, 2 links".</summary>
    public string Label =>
        $"{Thing}, {(State == GraphState.Confirmed ? "confirmed thing" : "draft thing")}, {Line}, {OntologyGraph.Count(Links, "link")}"
        + (Locked ? ", holds confidential details" : string.Empty)
        + (Problems > 0 ? $", {OntologyGraph.Count(Problems, "problem")}" : string.Empty);
}

/// <summary>An arrow on the graph, from the thing that holds the value to the thing it points at.</summary>
/// <param name="Kind">What it stands for.</param>
/// <param name="Thing">The thing it leaves.</param>
/// <param name="Link">The link's name; <c>is_a</c> for a kind.</param>
/// <param name="Target">The thing it points at.</param>
/// <param name="Wording">What its chip says, such as "reports to".</param>
/// <param name="Role">The far end's own name, such as "Manager"; <see langword="null"/> when that is the target's name.</param>
/// <param name="Sentence">The arrow as a sentence: "Each Employee reports to one Employee, the Manager."</param>
/// <param name="State">Its state.</param>
/// <param name="Lane">Its place among the arrows between the same two things, from 0.</param>
/// <param name="Lanes">How many arrows there are between them, so each gets its own curve.</param>
/// <param name="Problems">How many problems it has.</param>
public sealed record GraphEdge(
    GraphEdgeKind Kind, string Thing, string Link, string Target, string Wording, string? Role, string Sentence, GraphState State, int Lane, int Lanes, int Problems)
{
    /// <summary>A key no other arrow has, whatever characters the names hold.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{(Kind == GraphEdgeKind.IsA ? "a" : "l")}{Thing.Length}:{Thing}.{Link}");

    /// <summary>What a click on it selects.</summary>
    public OntologySelection Selection => Kind == GraphEdgeKind.IsA ? OntologySelection.OfKind(Thing) : OntologySelection.OfLink(Thing, Link);

    /// <summary>The arrow for a screen reader: its sentence and its state.</summary>
    public string Label => $"{Sentence}{(State == GraphState.Draft ? " A draft." : string.Empty)}{(Problems > 0 ? $" {OntologyGraph.Count(Problems, "problem")}." : string.Empty)}";
}

/// <summary>A box around the things of one source.</summary>
/// <param name="Source">The source.</param>
/// <param name="Label">What it says: "hr-db · database".</param>
/// <param name="Things">The things in it.</param>
/// <param name="More">How many tables NeuRail found in the source that aren't on the map.</param>
public sealed record GraphBox(string Source, string Label, IReadOnlyList<string> Things, int More);

/// <summary>
/// An ontology as a picture (spec §6.2): a circle per thing, an arrow per link and per <c>is_a</c>, a box per source. Pure:
/// the same document, suggestions, layout and problems give the same picture.
/// </summary>
public sealed class OntologyGraph
{
    private readonly ILookup<OntologySelection, OntologyProblem> _problems;

    private OntologyGraph(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphEdge> edges, IReadOnlyList<GraphBox> boxes, ILookup<OntologySelection, OntologyProblem> problems)
    {
        (Nodes, Edges, Boxes, _problems) = (nodes, edges, boxes, problems);
    }

    /// <summary>The circles, in the document's order.</summary>
    public IReadOnlyList<GraphNode> Nodes { get; }

    /// <summary>The arrows, in the document's order.</summary>
    public IReadOnlyList<GraphEdge> Edges { get; }

    /// <summary>The boxes, in the order their sources first appear.</summary>
    public IReadOnlyList<GraphBox> Boxes { get; }

    /// <summary>Draws a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="suggested">What NeuRail drafted, or <see langword="null"/>.</param>
    /// <param name="layout">Where things are; one without a place goes to the corner, so arrange it first.</param>
    /// <param name="problems">The document's problems.</param>
    /// <returns>The picture.</returns>
    public static OntologyGraph Build(OntologyDocument document, OntologyDocument? suggested, OntologyLayout layout, IReadOnlyList<OntologyProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(problems);
        var parts = new OntologyParts(document);
        var about = problems.SelectMany(problem => parts.At(problem.Issue.Path).Select(part => (part, problem))).ToLookup(each => each.part, each => each.problem);
        var edges = DrawEdges(document, about);
        var touching = edges.SelectMany(edge => new[] { edge.Thing, edge.Target }.Distinct(StringComparer.Ordinal))
            .CountBy(thing => thing, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var nodes = document.Classes.Select((pair, index) => Node(document, pair.Key, index, layout, touching.GetValueOrDefault(pair.Key), about)).ToList();
        return new OntologyGraph(nodes, edges, DrawBoxes(document, suggested), about);
    }

    /// <summary>The problems of a thing or a link.</summary>
    /// <param name="selection">The thing or link.</param>
    /// <returns>Its problems.</returns>
    public IEnumerable<OntologyProblem> ProblemsOf(OntologySelection selection) => _problems[selection];

    /// <summary>The tables NeuRail drafted a thing for that no thing on the map reads.</summary>
    /// <param name="document">The map.</param>
    /// <param name="suggested">What NeuRail drafted.</param>
    /// <returns>The drafted things' names.</returns>
    public static IReadOnlyList<string> NotOnTheMap(OntologyDocument document, OntologyDocument suggested)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(suggested);
        var homes = document.Classes.Keys.Select(document.HomeOf).OfType<OntologyHome>().ToHashSet();
        return [.. suggested.Classes.Keys.Where(name => !document.Classes.ContainsKey(name) && !(suggested.HomeOf(name) is { } home && homes.Contains(home)))];
    }

    internal static string Count(int count, string noun) => string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    private static GraphNode Node(
        OntologyDocument document, string thing, int index, OntologyLayout layout, int links, ILookup<OntologySelection, OntologyProblem> about)
    {
        var details = document.SlotNamesOf(thing).Select(name => (name, slot: document.SlotOf(thing, name)))
            .Where(each => each.slot is not null && !document.IsLink(each.slot)).ToList();
        var definition = document.Classes[thing];
        var source = definition.Annotation(OntologyAnnotations.Source);
        var place = layout.Things.GetValueOrDefault(thing) ?? new ThingPlace(0, 0, index % ThingColours.Count);
        var problems = about[OntologySelection.OfThing(thing)].ToList();
        return new GraphNode(
            thing,
            place.X,
            place.Y,
            links switch { <= 1 => 52, <= 4 => 60, _ => 68 },
            place.Colour,
            string.IsNullOrWhiteSpace(source) ? null : source,
            definition.IsConfirmed ? GraphState.Confirmed : GraphState.Draft,
            string.IsNullOrWhiteSpace(source) ? "no data yet" : document.ValuesOf(thing) is { } column ? $"values of {column}" : Count(details.Count, "detail"),
            details.Exists(each => ThingLook.IsConfidential(each.name, each.slot!)),
            problems.Count,
            problems.Count == 0 ? null : problems.Max(problem => problem.Issue.Severity))
        {
            Links = links,
        };
    }

    private static List<GraphEdge> DrawEdges(OntologyDocument document, ILookup<OntologySelection, OntologyProblem> about)
    {
        var edges = OntologyMapEdits.Links(document).Select(link =>
        {
            var wording = link.Title ?? (link.Thing == link.Target ? "is linked to" : document.ValuesOf(link.Target) is not null ? "has" : "belongs to");
            var role = OntologyNames.Same(link.Name, link.Target) ? null : OntologyNames.Words(link.Name);
            var many = link.Cardinality == LinkCardinality.Many ? "many" : "one";
            return new GraphEdge(
                GraphEdgeKind.Link, link.Thing, link.Name, link.Target, wording, role,
                $"Each {link.Thing} {wording} {many} {link.Target}{(role is null ? string.Empty : $", the {role}")}.",
                // As Chat sees it: a link counts once both its things do.
                document.IsConfirmed(link.Thing, link.Name) ? GraphState.Confirmed : GraphState.Draft, 0, 1, about[OntologySelection.OfLink(link.Thing, link.Name)].Count());
        }).ToList();
        edges.AddRange(document.Classes.Where(pair => pair.Value.IsA is { } parent && document.Classes.ContainsKey(parent)).Select(pair => new GraphEdge(
            GraphEdgeKind.IsA, pair.Key, "is_a", pair.Value.IsA!, "is a kind of", null, $"Each {pair.Key} is a kind of {pair.Value.IsA}.",
            pair.Value.IsConfirmed ? GraphState.Confirmed : GraphState.Draft, 0, 1, 0)));

        // Arrows between the same two things, whichever way they point, each get a lane of their own.
        var lanes = edges.CountBy(Ends).ToDictionary();
        var next = new Dictionary<(string, string), int>();
        return
        [
            .. edges.Select(edge =>
            {
                var ends = Ends(edge);
                next[ends] = next.GetValueOrDefault(ends) + 1;
                return edge with { Lane = next[ends] - 1, Lanes = lanes[ends] };
            }),
        ];
    }

    private static (string, string) Ends(GraphEdge edge) =>
        string.CompareOrdinal(edge.Thing, edge.Target) <= 0 ? (edge.Thing, edge.Target) : (edge.Target, edge.Thing);

    private static List<GraphBox> DrawBoxes(OntologyDocument document, OntologyDocument? suggested)
    {
        var more = suggested is null
            ? []
            : NotOnTheMap(document, suggested).Select(name => suggested.Classes[name].Annotation(OntologyAnnotations.Source)).OfType<string>()
                .CountBy(source => source, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        return
        [
            .. document.Classes.Where(pair => !string.IsNullOrWhiteSpace(pair.Value.Annotation(OntologyAnnotations.Source)))
                .GroupBy(pair => pair.Value.Annotation(OntologyAnnotations.Source)!, StringComparer.OrdinalIgnoreCase)
                .Select(group => new GraphBox(
                    group.Key,
                    $"{ThingLook.SourceName(group.Key)} · {Kind(group.Key, group.Select(pair => pair.Value.Annotation(OntologyAnnotations.Table)))}",
                    [.. group.Select(pair => pair.Key)],
                    more.GetValueOrDefault(group.Key))),
        ];
    }

    // A store's CSV and Excel files are read as tables; what else it holds is documents.
    private static string Kind(string source, IEnumerable<string?> tables) =>
        !ReferenceSyntax.Store.HasReferences(source) ? "database"
        : tables.Any(table => table is not null && (table.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || table.Contains(".xlsx", StringComparison.OrdinalIgnoreCase))) ? "files"
        : "documents";
}
