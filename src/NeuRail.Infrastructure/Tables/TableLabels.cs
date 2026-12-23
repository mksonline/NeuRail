using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Ontologies;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Redaction at the source (spec §5.5b): gives each column of a table just read its effective label, the stricter of the
/// ontology's label for its detail (or a name that looks personal) and the source's floor, so every text made from the
/// table masks it. With no ontology the columns are tagged by their names and the values read (DEC-108).
/// </summary>
internal static class TableLabels
{
    /// <summary>Labels a table's columns.</summary>
    /// <param name="query">What was read.</param>
    /// <param name="read">The table, how <c>neurail.table</c> names it, and the ontology it was read under.</param>
    /// <returns>The labelled table; the same one when nothing changes.</returns>
    public static Table Apply(DataTableQuery query, TableRead read)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(read);
        var table = read.Table;
        if (read.Ontology is not { } document)
        {
            return query.TagByHints ? OntologySensitivity.Apply(table, null, query.Floor) : Floored(table, query.Floor);
        }

        var (labels, stated) = Labels(document, query, read.Named);
        if (query.TagByHints)
        {
            table = ValueHinted(table, stated);
        }

        if (read.Tokens is { } tokens)
        {
            var confidential = labels.Where(pair => pair.Value == Sensitivity.Confidential).Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            table = ResultLabels.MarkConfidential(table, tokens, confidential);
        }

        return OntologySensitivity.Apply(table, labels, query.Floor);
    }

    /// <summary>
    /// Under an ontology the value hint still holds for a column whose detail states no sensitivity (DEC-108): attaching
    /// an ontology that says nothing about a column of card numbers doesn't unmask it. A stated label wins, so a column is
    /// shown by lowering it there, with a reason.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="stated">The columns whose detail states a sensitivity.</param>
    /// <returns>The table; the same one when no value hint holds.</returns>
    public static Table ValueHinted(Table table, IReadOnlySet<string> stated)
    {
        var hinted = SensitivityHints.Suggest(table)
            .Where(hint => hint.Reason == SensitivityHintReason.Values && !stated.Contains(hint.Column))
            .Select(hint => hint.Column)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Relabelled(table, (column, _) => hinted.Contains(column.Name) ? Sensitivity.Confidential : column.Sensitivity);
    }

    /// <summary>The table with other labels on its columns.</summary>
    /// <param name="table">The table.</param>
    /// <param name="label">A column's label, by the column and its place.</param>
    /// <returns>The table; the same one when no label changes.</returns>
    public static Table Relabelled(Table table, Func<TableColumn, int, Sensitivity?> label)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(label);
        var labels = table.Columns.Select(label).ToList();
        return labels.SequenceEqual(table.Columns.Select(column => column.Sensitivity)) ? table
            : new Table(table.Name, [.. table.Columns.Select((column, i) => column with { Sensitivity = labels[i] })], table.Rows, table.Sources) { Truncated = table.Truncated };
    }

    // The ontology's labels by column, over every thing that is or may be the table read (OntologyTableKey), and the columns
    // whose sensitivity it states.
    private static (Dictionary<string, Sensitivity> Labels, HashSet<string> Stated) Labels(OntologyDocument document, DataTableQuery query, string? named)
    {
        var source = query.Connection.IsEmpty ? ReferenceSyntax.Store.Reference(query.Store?.Trim() ?? string.Empty) : query.Connection.Name!;
        OntologyTableKey? read = named is null ? null : OntologyTableKey.Of(source, named);
        var labels = new Dictionary<string, Sensitivity>(StringComparer.OrdinalIgnoreCase);
        var stated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (thing, definition) in document.Classes)
        {
            var home = OntologyTableKey.Of(document, thing);
            if (read is { } wanted
                ? home?.MayBe(wanted) != true
                : definition.Annotation(OntologyAnnotations.Source) is not { } from || OntologyTableKey.SourceOf(from) != OntologyTableKey.SourceOf(source))
            {
                continue;
            }

            foreach (var (column, label) in OntologySensitivity.Columns(document, thing))
            {
                labels[column] = labels.TryGetValue(column, out var known) ? SensitivityHints.Stricter(known, label) : label;
            }

            // A label only switches the value hint off where it is surely about this table: a workbook thing that names
            // no sheet may be about another one.
            if (read is not null && home != read)
            {
                continue;
            }

            stated.UnionWith(document.SlotNamesOf(thing)
                .Select(detail => (detail, slot: document.SlotOf(thing, detail)))
                .Where(each => each.slot is not null && OntologySensitivity.Label(each.slot) is not null)
                .Select(each => each.slot!.Annotation(OntologyAnnotations.Column) ?? each.detail));
        }

        return (labels, stated);
    }

    // A read whose caller labels the columns itself (DataTableQuery.TagByHints off) gets the floor and nothing else.
    private static Table Floored(Table table, Sensitivity? floor) =>
        Relabelled(table, (column, _) => floor is { } least ? column.Sensitivity is { } own ? SensitivityHints.Stricter(own, least) : least : column.Sensitivity);
}

/// <summary>A table just read, with what its labels are found by.</summary>
/// <param name="Table">The table, not labelled yet.</param>
/// <param name="Named">How <c>neurail.table</c> names it; <see langword="null"/> for a query's result.</param>
/// <param name="Tokens">For a query the user wrote under an ontology, its tokens, so its result is labelled by where its values come from (<see cref="ResultLabels"/>).</param>
/// <param name="Ontology">The ontology it was read under, if any.</param>
internal sealed record TableRead(Table Table, string? Named, IReadOnlyList<QueryToken>? Tokens, OntologyDocument? Ontology);
