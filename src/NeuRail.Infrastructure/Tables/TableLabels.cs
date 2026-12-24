using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Descriptions;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Redaction at the source (spec §5.5b): gives each column of a table just read its effective label, the stricter of the
/// ontology's label for its detail (or a name that looks personal) and the source's floor, so every text made from the
/// table masks it. With no ontology the columns are tagged by their names and the values read (DEC-108).
/// </summary>
internal static class TableLabels
{
    private static readonly HashSet<string> NothingStated = [];

    // The two spellings of a file's name in a folder's rows.
    private static readonly HashSet<string> FileNames = new(StringComparer.OrdinalIgnoreCase) { StoreFolder.Name, StoreFolder.File };

    /// <summary>Labels a table's columns.</summary>
    /// <param name="query">What was read.</param>
    /// <param name="read">The table, how <c>neurail.table</c> names it, and the ontology it was read under.</param>
    /// <param name="shared">The Confidential columns known from every read of the tables it touches.</param>
    /// <param name="shown">The columns a person lowered the tag of, by place: they show, whatever else was found, but never below the floor.</param>
    /// <returns>The labelled table; the same one when nothing changes.</returns>
    public static Table Apply(DataTableQuery query, TableRead read, SharedTags shared, IReadOnlyDictionary<int, Sensitivity>? shown = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(read);
        var table = read.Table;
        if (read.Ontology is not { } document)
        {
            if (!query.TagByHints)
            {
                return Spelled(Known(Floored(table, query.Floor), read, shared, NothingStated), query, read, shared, NothingStated);
            }

            table = Shared(OntologySensitivity.Apply(table, null, query.Floor), read, shared);
            table = shown is not { Count: > 0 } ? table
                : Relabelled(table, (column, i) => shown.TryGetValue(i, out var label) ? SensitivityHints.Stricter(label, query.Floor ?? Sensitivity.Public) : column.Sensitivity);
            return Spelled(table, query, read, shared, NothingStated, shown);
        }

        var (labels, stated) = Labels(document, read);
        table = Known(query.TagByHints ? ValueHinted(table, stated) : table, read, shared, stated);

        if (read.Tokens is { } tokens)
        {
            var confidential = shared.Names(stated);
            confidential.UnionWith(labels.Where(pair => pair.Value == Sensitivity.Confidential).SelectMany(pair => new[] { pair.Key, TableBuilder.NameOf(pair.Key) }));
            table = ResultLabels.MarkConfidential(table, tokens, confidential);
        }

        return Spelled(OntologySensitivity.Apply(table, labels, query.Floor), query, read, shared, stated);
    }

    // A file's name is its name without the ending too, and its place spells both: hidden in one, it can't show in another,
    // nor when the ontology keeps the hidden one out of the read. OntologyColumnLabels says so of what an ontology states;
    // this is for what was found by the values and by earlier reads. What a person or the ontology shows on purpose stays
    // shown when it was only found: a name of either kind, and with no ontology also the place.
    private static Table Spelled(Table table, DataTableQuery query, TableRead read, SharedTags shared, HashSet<string> stated, IReadOnlyDictionary<int, Sensitivity>? shown = null)
    {
        if (!ReferenceSyntax.Store.HasReferences(read.Source) || !StoreFolder.IsFolder(read.Named))
        {
            return table;
        }

        var hidden = FileNames.Any(name =>
            shared.Holds(name, stated, isPart: false) || (table.IndexOf(name) is >= 0 and var at && table.Columns[at].Sensitivity == Sensitivity.Confidential));
        if (!hidden && query.TagByHints && !stated.Contains(StoreFolder.Name) && table.Columns.Count > 0)
        {
            // Any column gives the names: 101, 101.jpg and $store:HR/photos/101.jpg.
            hidden = SensitivityHints.LookSensitive(table.Rows.Select(row => Path.GetFileNameWithoutExtension(Table.CellText(row[0]))).Where(name => name.Length > 0).Take(SensitivityHints.MaxSampleValues));
        }

        // Marked by a person, either one, it stays masked in every spelling, whatever else says that one may show.
        var isMarked = FileNames.Any(name => shared.Holds(name, FileNames, isPart: false));
        return !hidden ? table : Relabelled(table, (column, i) => !isMarked && IsShown(column, i) ? column.Sensitivity : Sensitivity.Confidential);

        bool IsShown(TableColumn column, int i) => shown?.ContainsKey(i) == true || (stated.Contains(column.Name) && FileNames.Contains(column.Name));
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

    // With no ontology a query's result is labelled as under one (ResultLabels), but a plain COUNT shows.
    private static Table Shared(Table table, TableRead read, SharedTags shared)
    {
        if (read.Tokens is not { } tokens)
        {
            return Known(table, read, shared, NothingStated);
        }

        var names = shared.Names(NothingStated);
        names.UnionWith(SensitiveNames(tokens));
        return ResultLabels.MarkConfidential(table, tokens, names, showCounts: true);
    }

    // The query's own names that look personal, for a table nobody has described yet: SELECT salary AS pay. What stands
    // where a table's name does, after a SELECT's own FROM or a JOIN, is no column.
    private static IEnumerable<string> SensitiveNames(IReadOnlyList<QueryToken> tokens)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        var selects = new Stack<bool>([false]);
        var isTable = false;
        for (var i = 0; i < read.Count; i++)
        {
            var token = read[i];
            if (!isTable && token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName && SensitivityHints.IsSensitiveName(token.Value))
            {
                yield return token.Value;
            }

            // Not the FROM of TRIM('.' FROM email) or of IS DISTINCT FROM.
            isTable = token.Is("JOIN") || (token.Is("FROM") && selects.Peek() && !read[i - 1].Is("DISTINCT"));
            if (token.Text == "(")
            {
                selects.Push(false);
            }
            else if (token.Text == ")" && selects.Count > 1)
            {
                selects.Pop();
            }
            else if (token.Is("SELECT"))
            {
                selects.Pop();
                selects.Push(true);
            }
        }
    }

    // A whole read's columns that an earlier read found Confidential count as if this one had found them by their values.
    private static Table Known(Table table, TableRead read, SharedTags shared, HashSet<string> stated) =>
        read.Tokens is not null || shared.IsEmpty ? table
            : Relabelled(table, (column, _) => shared.Holds(column.Name, stated, isPart: read.Ontology is not null) ? Sensitivity.Confidential : column.Sensitivity);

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

    // The ontology's labels by column (OntologyColumnLabels), over every thing that is or may be the table read, and the
    // columns whose sensitivity it states.
    private static (Dictionary<string, Sensitivity> Labels, HashSet<string> Stated) Labels(OntologyDocument document, TableRead source)
    {
        OntologyTableKey? read = source.Named is null ? null : OntologyTableKey.Of(source.Source, source.Named);
        var from = OntologyTableKey.SourceOf(source.Source);
        var all = new OntologyColumnLabels(document);
        var labels = new Dictionary<string, Sensitivity>(StringComparer.OrdinalIgnoreCase);
        var details = new List<(string Table, string Column, bool IsStated)>();
        var sure = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var column in all.Columns.Where(column => read is { } wanted ? column.Table.MayBe(wanted) : IsOfSource(column)))
        {
            labels[column.Column] = (read is { } table ? all.On(table, column.Column) : all.OnSource(source.Source, column.Column)) ?? column.Label;
            details.AddRange(column.Details.Where(each => IsSure(each.Thing, column.Table))
                .Select(each => (read is null ? OntologyTableKey.Fold(TableOf(each.Thing)) : string.Empty, column.Column, each.IsStated)));
        }

        // A query's result doesn't say which table a column is of: a label on one table's email says nothing of another's,
        // so every table that has the column must state it.
        var stated = details.GroupBy(each => each.Column, StringComparer.OrdinalIgnoreCase)
            .Where(column => column.GroupBy(each => each.Table, StringComparer.Ordinal).All(table => table.Any(each => each.IsStated)))
            .Select(column => column.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (labels, stated);

        string TableOf(string thing) => document.Classes[thing].Annotation(OntologyAnnotations.Table) ?? string.Empty;

        // A thing that names the source but no table yet counts for a query of the source too.
        bool IsOfSource(OntologyColumn column) =>
            document.Classes[column.Details[0].Thing].Annotation(OntologyAnnotations.Source) is { } own && OntologyTableKey.SourceOf(own) == from;

        // A label only switches the value hint off where it is surely about this table: a workbook thing that names
        // no sheet may be about another one, and hr.pay isn't sales.pay.
        bool IsSure(string thing, OntologyTableKey home)
        {
            if (!sure.TryGetValue(thing, out var known))
            {
                sure[thing] = known = read is null
                    || (home == read && (ReferenceSyntax.Store.HasReferences(source.Source) || SourceStructure.Named(source.Named!, [TableOf(thing)], each => each).Count > 0));
            }

            return known;
        }
    }

    // A read whose caller labels the columns itself (DataTableQuery.TagByHints off) gets the floor and nothing else.
    private static Table Floored(Table table, Sensitivity? floor) =>
        Relabelled(table, (column, _) => floor is { } least ? column.Sensitivity is { } own ? SensitivityHints.Stricter(own, least) : least : column.Sensitivity);
}

/// <summary>A table just read, with what its labels are found by.</summary>
/// <param name="Table">The table, not labelled yet.</param>
/// <param name="Source">The source: the credential's name, or the store's reference.</param>
/// <param name="Named">How <c>neurail.table</c> names it; <see langword="null"/> for a query's result.</param>
/// <param name="Tokens">For a query the user wrote, its tokens, so its result is labelled by where its values come from (<see cref="ResultLabels"/>).</param>
/// <param name="Ontology">The ontology it was read under, if any.</param>
internal sealed record TableRead(Table Table, string Source, string? Named, IReadOnlyList<QueryToken>? Tokens, OntologyDocument? Ontology)
{
    /// <summary>The tables whose lowered tags count in this read because the ontology says nothing about the column (DEC-134).</summary>
    public IReadOnlyList<OntologyTableKey> Lowered { get; init; } = [];
}
