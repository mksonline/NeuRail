using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>What Check on data found, and the ontology it checked, so an edit drops only what it made untrue.</summary>
/// <param name="Report">What it found.</param>
/// <param name="Document">The ontology it checked.</param>
public sealed record CheckedOnData(OntologySampleReport Report, OntologyDocument Document)
{
    /// <summary>Whether the ontology only had states and matches written to it since, so everything found still holds.</summary>
    /// <param name="document">The ontology now.</param>
    /// <returns><see langword="true"/> when nothing else changed.</returns>
    public bool StillHolds(OntologyDocument document) => ReferenceEquals(document, Document) || Plain(document).Equals(Plain(Document));

    /// <summary>What still holds after edits: the links that match on the same columns, the counts of values, and the suggestions nobody acted on.</summary>
    /// <param name="document">The ontology now.</param>
    /// <returns>The report without the rest.</returns>
    public OntologySampleReport For(OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return StillHolds(document) ? Report : Report with
        {
            Links = [.. Report.Links.Where(match => Joins(document, match) is { } now && now == Joins(Document, match))],
            Suggestions = [.. Report.Suggestions.Where(each => OntologySuggestions.Stands(each, document, Document))],
            Issues = [],
        };
    }

    /// <summary>The report with a thing made from a column counted: the suggestion it was made of carried its count.</summary>
    /// <param name="thing">The thing.</param>
    /// <param name="column">The column it is made from.</param>
    /// <param name="distinct">How many different values it has.</param>
    /// <returns>The same check, with the count.</returns>
    public CheckedOnData Counted(string thing, string column, int distinct) =>
        this with { Report = Report with { Values = [.. Report.Values.Where(count => count.Thing != thing), new OntologyValueCount(thing, column, distinct, false)] } };

    // The columns and tables the link was measured on.
    private static (string?, string?, string?, OntologyHome?, OntologyHome?)? Joins(OntologyDocument document, OntologyLinkMatch match)
    {
        if (!document.Classes.ContainsKey(match.Thing) || document.SlotOf(match.Thing, match.Link) is not { } link || !document.IsLink(link) || !document.Classes.ContainsKey(link.Range!))
        {
            return null;
        }

        var key = document.SlotNamesOf(link.Range!).FirstOrDefault(detail => document.SlotOf(link.Range!, detail)?.Identifier == true);
        return (link.Range, OntologyMapEdits.MatchColumn(document, match.Thing, match.Link), key is null ? null : OntologyMapEdits.ColumnOf(key, document.SlotOf(link.Range!, key)!),
            document.HomeOf(match.Thing), document.HomeOf(link.Range!));
    }

    private static OntologyDocument Plain(OntologyDocument document)
    {
        foreach (var (name, slot) in document.Slots.ToList())
        {
            document = document with { Slots = document.Slots.SetItem(name, Plain(slot)) };
        }

        foreach (var (name, thing) in document.Classes.ToList())
        {
            var usage = thing.SlotUsage;
            foreach (var (detail, slot) in usage.ToList())
            {
                usage = Plain(slot) is var plain && plain.Equals(new OntologySlot()) ? usage.Remove(detail) : usage.SetItem(detail, plain);
            }

            document = document with { Classes = document.Classes.SetItem(name, thing with { SlotUsage = usage, Annotations = thing.Annotations.Remove(OntologyAnnotations.Status) }) };
        }

        return document;
    }

    private static OntologySlot Plain(OntologySlot slot) => slot with { Annotations = slot.Annotations.Remove(OntologyAnnotations.Status).Remove(OntologyAnnotations.Match) };
}
