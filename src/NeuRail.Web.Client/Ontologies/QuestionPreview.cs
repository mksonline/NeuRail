using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// Try a question (spec §5.8): what Chat would use for it, worked out in the browser without running anything. It has no
/// matching of its own: the things, links and reads are those of the context pack Chat builds
/// (<see cref="OntologyContextPackBuilder"/>).
/// </summary>
/// <param name="Things">The confirmed things Chat would use.</param>
/// <param name="Links">The confirmed links between them, the only ones it may join on.</param>
/// <param name="Reads">What it would read, one statement per source and thing; no value of the question is in one.</param>
/// <param name="NotRead">The things it can't read, with the reason.</param>
/// <param name="Masked">The details whose column is Confidential, as <c>Employee.Salary</c>: named to Chat, their values masked. Values that look personal are masked too when they are read, which can't be known here.</param>
/// <param name="NotUsed">The confirmed things the question leaves out.</param>
/// <param name="Drafts">The drafts the question names, which Chat ignores until they are confirmed: things, and links between things it uses.</param>
/// <param name="NamedNothing">Whether the question names nothing confirmed, so Chat would look at everything confirmed.</param>
/// <param name="Truncated">Whether that is more than fits, so Chat is told only a part.</param>
public sealed record QuestionPreview(
    IReadOnlyList<string> Things,
    IReadOnlyList<OntologyPackLink> Links,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> NotRead,
    IReadOnlyList<string> Masked,
    IReadOnlyList<string> NotUsed,
    IReadOnlyList<OntologySelection> Drafts,
    bool NamedNothing,
    bool Truncated)
{
    /// <summary>Works out what Chat would do with a question.</summary>
    /// <param name="document">The ontology.</param>
    /// <param name="question">The question.</param>
    /// <returns>The preview.</returns>
    public static QuestionPreview Of(OntologyDocument document, string? question)
    {
        ArgumentNullException.ThrowIfNull(document);
        var asked = question ?? string.Empty;
        var pack = OntologyContextPackBuilder.Build(document, asked);
        var used = pack.Things.ToHashSet(StringComparer.Ordinal);
        var (reads, skipped) = OntologyContextPackBuilder.Reads(document, pack.Things, null, document.Name ?? "ontology", TableLimits.TextRows);
        var named = OntologyContextPackBuilder.Named(document, asked, drafts: true);
        return new QuestionPreview(
            pack.Things,
            pack.Links,
            [.. reads.Select(read => $"{ThingLook.SourceName(read.Source)}: {read.Statement}")],
            skipped,
            Hidden(document, pack.Things),
            [.. document.Classes.Where(pair => pair.Value.IsConfirmed && !used.Contains(pair.Key)).Select(pair => pair.Key)],
            [
                .. named.Where(thing => !document.Classes[thing].IsConfirmed).Select(OntologySelection.OfThing),
                .. OntologyMapEdits.Links(document).Where(link => named.Contains(link.Thing) && named.Contains(link.Target) && used.Contains(link.Thing) && used.Contains(link.Target)
                    && !document.IsConfirmed(link.Thing, link.Name)).Select(link => OntologySelection.OfLink(link.Thing, link.Name)),
            ],
            OntologyContextPackBuilder.Named(document, asked).Count == 0,
            pack.Truncated);
    }

    // A column is masked by the strictest label any detail gives it, a link's column too, as the read labels it.
    private static List<string> Hidden(OntologyDocument document, IReadOnlyList<string> things)
    {
        var labels = new OntologyColumnLabels(document);
        return
        [
            .. things.SelectMany(thing =>
            {
                var table = OntologyTableKey.Of(document, thing) ?? OntologyTableKey.Nowhere(thing);
                return document.SlotNamesOf(thing)
                    .Where(detail => document.SlotOf(thing, detail) is { } slot && labels.On(table, OntologyNames.ColumnOf(detail, slot)) == Sensitivity.Confidential && document.IsConfirmed(thing, detail))
                    .Select(detail => $"{thing}.{detail}");
            }),
        ];
    }

    /// <summary>Whether Chat would use an arrow of the graph.</summary>
    /// <param name="edge">The arrow.</param>
    /// <returns><see langword="true"/> when it is one of the links Chat may join on.</returns>
    public bool Uses(GraphEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);
        return edge.Kind == GraphEdgeKind.Link && Links.Any(link => link.From == edge.Thing && link.Name == edge.Link);
    }
}
