using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Ontologies;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Holds a tag that was lowered on a source to the table it was lowered on (DEC-133, DEC-134). An ontology takes it over
/// where its thing is written exactly like that table; this is the other half: the read must write the table so too. With
/// no schema, <c>pay</c> can be the login's own table or a synonym, and <c>pay.csv</c> another file than <c>Pay.csv</c>, though
/// the ontology lets both be read as <c>hr.pay</c> and <c>Pay.csv</c>. What the ontology says itself holds as it always did.
/// </summary>
internal static class MapLowerings
{
    /// <summary>The ontology one read is labelled by.</summary>
    /// <param name="ontology">The ontology the read names, or <see langword="null"/>.</param>
    /// <param name="source">The source read: the credential's name, or the store's reference.</param>
    /// <param name="named">The table or file, as the read writes it; <see langword="null"/> for a query.</param>
    /// <param name="tokens">For a query, its tokens.</param>
    /// <returns>The ontology with what people said on its sources, without the lowered tags that this read can't be sure of.</returns>
    public static OntologyDocument? For(LaidOntology? ontology, string source, string? named, IReadOnlyList<QueryToken>? tokens)
    {
        if (ontology is not { } both || ReferenceEquals(both.Map, both.Laid))
        {
            return ontology?.Laid;
        }

        var (map, laid) = (both.Map, both.Laid);
        var isFile = ReferenceSyntax.Store.HasReferences(source);
        var classes = laid.Classes;
        foreach (var (name, thing) in laid.Classes)
        {
            if (!ReferenceEquals(thing, map.Classes[name])
                && laid.HomeOf(name) is { } home
                && OntologyTableKey.SourceOf(home.Source) == OntologyTableKey.SourceOf(source)
                && !(tokens is not null ? IsOnly(tokens, home.Table) : IsSame(named!.Trim(), home.Table, isFile)))
            {
                classes = classes.SetItem(name, WithoutLowered(map, laid, name));
            }
        }

        return laid with { Classes = classes };
    }

    private static OntologyClass WithoutLowered(OntologyDocument map, OntologyDocument laid, string name)
    {
        var thing = laid.Classes[name];
        var usage = thing.SlotUsage;
        foreach (var (detail, slot) in thing.SlotUsage)
        {
            if (OntologySensitivity.Label(slot) is < Sensitivity.Confidential && map.SlotOf(name, detail)?.Annotations.ContainsKey(OntologyAnnotations.Sensitivity) != true)
            {
                usage = usage.SetItem(detail, slot with
                {
                    Annotations = slot.Annotations.Remove(OntologyAnnotations.Sensitivity).Remove(OntologyAnnotations.SensitivityOverride),
                });
            }
        }

        return thing with { SlotUsage = usage };
    }

    // A source with schemas names its tables with them. One without, such as SQLite, takes a name in any case.
    private static bool IsSame(string written, string table, bool isFile) =>
        string.Equals(written, table, isFile || table.Contains('.', StringComparison.Ordinal) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    // Judged on every place the table's name stands in the query, not on what follows FROM, so none is missed: each must be
    // the table in full, or what a column is written after (pay.email), whose table stands elsewhere.
    private static bool IsOnly(IReadOnlyList<QueryToken> tokens, string table)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        var own = OntologyTableKey.Fold(table.Split('.')[^1]);
        for (var i = 0; i < read.Count; i++)
        {
            if (IsName(read[i]) && OntologyTableKey.Fold(read[i].Value) == own && !(i + 1 < read.Count && read[i + 1].Text == ".") && !IsSame(Whole(read, i), table, isFile: false))
            {
                return false;
            }
        }

        return true;
    }

    // hr.pay, back from pay; an empty part, as in hr..pay, stays empty and fits no table.
    private static string Whole(List<QueryToken> read, int last)
    {
        var name = read[last].Value;
        for (var i = last - 1; i >= 0 && read[i].Text == ".";)
        {
            var isPart = i > 0 && IsName(read[i - 1]);
            name = $"{(isPart ? read[i - 1].Value : string.Empty)}.{name}";
            i -= isPart ? 2 : 1;
        }

        return name;
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName or QueryTokenKind.Text;
}
