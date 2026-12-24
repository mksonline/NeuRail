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

    /// <summary>What changed since the ontology was last saved: <see cref="OntologyChangeKind.Added"/>, <see cref="OntologyChangeKind.Changed"/> or nothing.</summary>
    public OntologyChangeKind? Change { get; init; }

    /// <summary>The circle as a sentence, for a screen reader: "Employee, confirmed thing, 4 details, 2 links".</summary>
    public string Label =>
        $"{Thing}, {(State == GraphState.Confirmed ? "confirmed thing" : "draft thing")}, {Line}, {OntologyGraph.Count(Links, "link")}"
        + (Locked ? ", holds confidential details" : string.Empty)
        + (Problems > 0 ? $", {OntologyGraph.Count(Problems, "problem")}" : string.Empty)
        + (Change is { } change ? $", {OntologyGraph.SinceSaved(change)}" : string.Empty);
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
    /// <summary>What changed since the ontology was last saved, as for <see cref="GraphNode.Change"/>.</summary>
    public OntologyChangeKind? Change { get; init; }

    /// <summary>A key no other arrow has, whatever characters the names hold.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{(Kind == GraphEdgeKind.IsA ? "a" : "l")}{Thing.Length}:{Thing}.{Link}");

    /// <summary>What a click on it selects.</summary>
    public OntologySelection Selection => Kind == GraphEdgeKind.IsA ? OntologySelection.OfKind(Thing) : OntologySelection.OfLink(Thing, Link);

    /// <summary>The arrow for a screen reader: its sentence and its state.</summary>
    public string Label => $"{Sentence}{(State == GraphState.Draft ? " A draft." : string.Empty)}{(Problems > 0 ? $" {OntologyGraph.Count(Problems, "problem")}." : string.Empty)}{(Change is { } change ? $" It was {OntologyGraph.SinceSaved(change)}." : string.Empty)}";
}

/// <summary>
/// Something proposed and not in the ontology (spec §5.7): what Check on data suggests, or a sentence someone typed. It is
/// drawn dashed in the accent colour with a "?", to accept or to dismiss.
/// </summary>
/// <param name="Key">Names it: the suggestion's key, or <c>tell:</c> and the proposal's id.</param>
/// <param name="Thing">The thing it is about.</param>
/// <param name="Name">What its chip or its circle says, such as "Designation?".</param>
/// <param name="Sentence">It as a sentence, for the verdict's buttons.</param>
/// <param name="X">The place of its circle, or of its chip when it is an ID.</param>
/// <param name="Y">The place from the top.</param>
/// <param name="Node">Its circle's key on the canvas, when it proposes a thing; no thing has a key like it.</param>
/// <param name="Edge">Its arrow, when it proposes a link or a thing that is linked.</param>
public sealed record GraphGuess(string Key, string Thing, string Name, string Sentence, double X, double Y, string? Node, GraphEdge? Edge);

/// <summary>A source's box that is collapsed: one tile in place of its things.</summary>
/// <param name="Source">The source.</param>
/// <param name="Label">What it says: "hr-db · database".</param>
/// <param name="Count">How many things are in it.</param>
/// <param name="X">The tile's centre, from the left.</param>
/// <param name="Y">The tile's centre, from the top.</param>
public sealed record GraphTile(string Source, string Label, int Count, double X, double Y)
{
    /// <summary>The tile's key on the canvas; no thing has a name like it.</summary>
    public string Key => KeyOf(Source);

    internal static string KeyOf(string source) => $"box:{source.ToUpperInvariant()}";
}

/// <summary>The arrows between two ends of which one is a tile, drawn as one.</summary>
/// <param name="From">The thing or tile they leave.</param>
/// <param name="To">The thing or tile they point at.</param>
/// <param name="Links">How many there are.</param>
/// <param name="State">Confirmed when Chat uses any of them.</param>
public sealed record GraphBundle(string From, string To, int Links, GraphState State)
{
    /// <summary>A key no other arrow has.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"b{From.Length}:{From}>{To}");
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
public sealed partial class OntologyGraph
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

    /// <summary>The things the saved ontology has and this one doesn't.</summary>
    public IReadOnlyList<string> Removed { get; private init; } = [];

    /// <summary>What is proposed and not in the ontology.</summary>
    public IReadOnlyList<GraphGuess> Guesses { get; private init; } = [];

    /// <summary>The collapsed boxes.</summary>
    public IReadOnlyList<GraphTile> Tiles { get; private init; } = [];

    /// <summary>The arrows to and from the collapsed boxes, gathered.</summary>
    public IReadOnlyList<GraphBundle> Bundles { get; private init; } = [];

    /// <summary>The things inside the collapsed boxes, which have no circle of their own, with their tile's key.</summary>
    public IReadOnlyDictionary<string, string> Inside { get; private init; } = new Dictionary<string, string>();

    /// <summary>Whether a thing has a circle of its own.</summary>
    /// <param name="thing">The thing.</param>
    /// <returns><see langword="false"/> for one in a collapsed box.</returns>
    public bool Shows(string thing) => !Inside.ContainsKey(thing);

    /// <summary>Draws a document.</summary>
    /// <param name="document">The document.</param>
    /// <param name="suggested">What NeuRail drafted, or <see langword="null"/>.</param>
    /// <param name="layout">Where things are; one without a place goes to the corner, so arrange it first.</param>
    /// <param name="problems">The document's problems.</param>
    /// <param name="saved">The document as last saved, to mark what changed since; <see langword="null"/> to mark nothing.</param>
    /// <param name="report">What the last Check on data found, for the counts of values and the suggestions.</param>
    /// <param name="proposals">What someone typed and hasn't answered yet.</param>
    /// <param name="effective">The document with what people said on its sources, for what counts and what is masked; <see langword="null"/> for the document itself.</param>
    /// <returns>The picture.</returns>
    public static OntologyGraph Build(
        OntologyDocument document, OntologyDocument? suggested, OntologyLayout layout, IReadOnlyList<OntologyProblem> problems, OntologyDocument? saved = null, OntologySampleReport? report = null,
        IReadOnlyList<OntologyProposal>? proposals = null, OntologyDocument? effective = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(problems);
        var parts = new OntologyParts(document);
        var about = problems.SelectMany(problem => parts.At(problem.Issue.Path).Select(part => (part, problem))).ToLookup(each => each.part, each => each.problem);
        var used = effective ?? document;
        var edges = DrawEdges(used, about);
        var touching = edges.SelectMany(edge => new[] { edge.Thing, edge.Target }.Distinct(StringComparer.Ordinal))
            .CountBy(thing => thing, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var nodes = document.Classes.Select((pair, index) => Node(used, pair.Key, index, layout, touching.GetValueOrDefault(pair.Key), about)).ToList();
        var graph = new OntologyGraph(nodes, edges, DrawBoxes(document, suggested), about);
        if (report is { Values.Count: > 0 })
        {
            graph = graph.With([.. nodes.Select(node => node with { Line = Values(document, node.Thing, report) ?? node.Line })], edges);
        }

        graph = saved is null || saved.Equals(document) ? graph : graph.Since(document, saved);
        return graph.Gathered(layout).Guessing(document, OntologySuggestions.Open(report, layout, document), proposals ?? []);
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

    /// <summary>A link as a sentence: "Each Employee reports to one Employee, the Manager."</summary>
    /// <param name="thing">The thing that holds it.</param>
    /// <param name="wording">Its wording.</param>
    /// <param name="cardinality">One or many.</param>
    /// <param name="target">The thing it points at.</param>
    /// <param name="role">The far end's own name, if it has one.</param>
    /// <returns>The sentence.</returns>
    internal static string Sentence(string thing, string wording, LinkCardinality cardinality, string target, string? role) =>
        $"Each {thing} {wording} {(cardinality == LinkCardinality.Many ? "many" : "one")} {target}{(role is null ? string.Empty : $", the {role}")}.";

    /// <summary>What a link says when nobody has worded it.</summary>
    /// <param name="document">The document.</param>
    /// <param name="thing">The thing that holds it.</param>
    /// <param name="target">The thing it points at.</param>
    /// <returns>The wording.</returns>
    internal static string PlainWording(OntologyDocument document, string thing, string target) =>
        thing == target ? "is linked to" : document.ValuesOf(target) is not null ? "has" : "belongs to";

    internal static string SinceSaved(OntologyChangeKind change) => change == OntologyChangeKind.Added ? "added since you saved" : "changed since you saved";

    // "14 values" of a thing made from a column, when they were counted in the column it reads now.
    private static string? Values(OntologyDocument document, string thing, OntologySampleReport report) =>
        document.ValuesOf(thing) is { } column && report.Values.FirstOrDefault(count => count.Thing == thing && string.Equals(count.Column, column, StringComparison.OrdinalIgnoreCase)) is { } found
            ? string.Create(CultureInfo.InvariantCulture, $"{found.Distinct}{(found.Capped ? "+" : string.Empty)} value{(found is { Distinct: 1, Capped: false } ? string.Empty : "s")}")
            : null;

    private OntologyGraph With(IReadOnlyList<GraphNode> nodes, IReadOnlyList<GraphEdge> edges) =>
        new(nodes, edges, Boxes, _problems) { Removed = Removed, Guesses = Guesses, Tiles = Tiles, Bundles = Bundles, Inside = Inside };

    // Marks what was added or changed since the ontology was saved. A thing that lives where a saved one did was renamed.
    private OntologyGraph Since(OntologyDocument document, OntologyDocument saved)
    {
        var was = document.Classes.Keys.ToDictionary(thing => thing, thing => Before(document, thing, saved), StringComparer.Ordinal);
        OntologyChangeKind? OfThing(string thing) => was[thing] is not { } before ? OntologyChangeKind.Added
            : before != thing || !SameThing(document, thing, saved, before) ? OntologyChangeKind.Changed : null;
        OntologyChangeKind? OfLink(GraphEdge edge) => was[edge.Thing] is not { } before || saved.SlotOf(before, edge.Link) is not { } slot || !saved.IsLink(slot) ? OntologyChangeKind.Added
            : slot.Equals(document.SlotOf(edge.Thing, edge.Link)) || (was[edge.Target] == slot.Range && (slot with { Range = edge.Target }).Equals(document.SlotOf(edge.Thing, edge.Link))) ? null : OntologyChangeKind.Changed;
        var kept = was.Values.OfType<string>().ToHashSet(StringComparer.Ordinal);
        var marked = With(
            [.. Nodes.Select(node => OfThing(node.Thing) is { } change ? node with { Change = change } : node)],
            [.. Edges.Select(edge => edge.Kind == GraphEdgeKind.Link && OfLink(edge) is { } change ? edge with { Change = change } : edge)]);
        return new OntologyGraph(marked.Nodes, marked.Edges, Boxes, _problems) { Removed = [.. saved.Classes.Keys.Where(name => !kept.Contains(name))] };
    }

    private static string? Before(OntologyDocument document, string thing, OntologyDocument saved) =>
        saved.Classes.ContainsKey(thing) ? thing
        : document.HomeOf(thing) is { } home ? saved.Classes.Keys.FirstOrDefault(other => !document.Classes.ContainsKey(other) && saved.HomeOf(other)?.Equals(home) == true)
        : null;

    // Its own words and its plain details; its links carry marks of their own.
    private static bool SameThing(OntologyDocument document, string thing, OntologyDocument saved, string before)
    {
        var (now, then) = (document.Classes[thing], saved.Classes[before]);
        return now.Equals(then with { Slots = now.Slots, SlotUsage = now.SlotUsage }) && Plain(document, thing).SequenceEqual(Plain(saved, before));

        static IEnumerable<(string, OntologySlot)> Plain(OntologyDocument of, string name) =>
            of.SlotNamesOf(name).Select(slot => (slot, of.SlotOf(name, slot))).Where(each => each.Item2 is not null && !of.IsLink(each.Item2)).Select(each => (each.slot, each.Item2!));
    }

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
            var wording = link.Title ?? PlainWording(document, link.Thing, link.Target);
            var role = OntologyNames.Same(link.Name, link.Target) ? null : OntologyNames.Words(link.Name);
            return new GraphEdge(
                GraphEdgeKind.Link, link.Thing, link.Name, link.Target, wording, role,
                Sentence(link.Thing, wording, link.Cardinality, link.Target, role),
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
