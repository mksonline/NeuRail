using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// Which columns of a read a person's lowered tags let show. A tag is found loosely, a lowering exactly: a column shows
/// only when the source's structure proves that it is a column that was lowered and can't be one of another table.
/// Whether the source changed since only adds a reminder (<see cref="SourceReview"/>).
/// </summary>
internal static class LoweredColumns
{
    /// <summary>What a read's columns are, as far as the read itself says.</summary>
    /// <param name="read">The read.</param>
    /// <returns>Its tables and columns; <see langword="null"/> for a query that isn't simple enough to tell.</returns>
    public static ReadShape? ShapeOf(TableRead read)
    {
        if (read.Tokens is not { } tokens)
        {
            return Whole(read.Named!, read.Table);
        }

        return PlainSelect.Of(tokens) switch
        {
            { IsStar: true, Tables: [var table] } => Whole(table, read.Table),
            { IsStar: false } select when select.Columns.Count == read.Table.Columns.Count => new ReadShape(select.Tables, select.Columns, IsWhole: false),
            _ => null,
        };
    }

    /// <summary>The columns that show.</summary>
    /// <param name="read">The read.</param>
    /// <param name="shape">Its shape.</param>
    /// <param name="edited">The edits of the tables it may name.</param>
    /// <param name="looks">The source, as it is now.</param>
    /// <returns>The tags of the columns that show, by their place in the result, and what keeps others masked.</returns>
    public static LoweredResult Of(TableRead read, ReadShape shape, IReadOnlyList<EditedObject> edited, SourceLooks looks)
    {
        var tables = new List<List<(SourceStructure Structure, SourceEdits Edits, Func<string, IReadOnlyList<string>> Columns)>>();
        foreach (var table in shape.Tables)
        {
            var named = looks.Named(table);
            if (named.Count == 0 || named.Any(look => !SaysWhich(table, look.Structure) || edited.Any(each => each.Object == look.Structure.Object && each.Name != look.Structure.Name)) || (looks.IsCut && !(named.Count == 1 && named[0].Structure.Name == table.Trim())))
            {
                // Not in the catalog, such as a synonym or a function, or with no schema, when a synonym may be meant that
                // the catalog doesn't list; a file written another way (pay.csv and Pay.csv can be two); or a catalog too
                // big to rule out a second table of the name.
                return LoweredResult.NotKnown(read, shape, edited);
            }

            tables.Add([.. named.Select(look => (look.Structure, edited.FirstOrDefault(each => each.Object == look.Structure.Object)?.Edits ?? SourceEdits.None, ColumnsOf(look.Structure, shape.IsWhole)))]);
        }

        var objects = tables.SelectMany(each => each).ToList();

        if (shape.IsWhole && !objects.Exists(each => TableDescriber.NamesFit(each.Structure.Columns, read.Table)))
        {
            return LoweredResult.NotKnown(read, shape, edited);
        }

        var shown = new Dictionary<int, Sensitivity>();
        for (var i = 0; i < shape.Columns.Count; i++)
        {
            // Every column of every table that this one may be: each must be lowered. A table the query names for it must have it.
            if (shape.Columns[i] is { } column && (column.Table is { } at ? tables[at] : objects).ConvertAll(each => (each.Edits, Names: each.Columns(column.Name))) is var found
                && (column.Table is not null ? found.TrueForAll(each => each.Names.Count > 0) : found.Exists(each => each.Names.Count > 0))
                && found.SelectMany(each => each.Names.Select(name => each.Edits.Columns.GetValueOrDefault(name)?.Label ?? Sensitivity.Confidential)).Max() is < Sensitivity.Confidential and var label)
            {
                shown[i] = label;
            }
        }

        return new LoweredResult(shown, [], shown.Count == 0 && !shape.IsWhole ? [] : [.. objects.Select(each => (each.Structure.Name, Review: SourceReview.Of(each.Structure, each.Edits, looks.Place))).Where(each => each.Review.IsDue).DistinctBy(each => each.Name)]);
    }

    private static ReadShape Whole(string named, Table table) => new([named], [.. table.Columns.Select(column => new SelectedColumn(column.Name, 0))], IsWhole: true);

    // Where tables have schemas, a name without one is the login's own table or synonym, whatever the catalog lists.
    private static bool SaysWhich(string written, SourceStructure structure) => structure.IsFile || SourceStructure.HasSchema(written) || !SourceStructure.HasSchema(structure.Name);

    // A whole read makes names fit for formulas; a query writes them as the source does, in any case.
    private static Func<string, IReadOnlyList<string>> ColumnsOf(SourceStructure structure, bool isWhole)
    {
        if (!isWhole)
        {
            var byName = structure.Columns.ToLookup(column => OntologyTableKey.Fold(column.Name), column => column.Name, StringComparer.Ordinal);
            return name => [.. byName[OntologyTableKey.Fold(name)]];
        }

        var names = SharedTags.Of(structure);
        var own = structure.Columns.Select(column => column.Name).ToHashSet(StringComparer.Ordinal);
        return name => [.. names.Sources(name).Where(own.Contains)];
    }
}

/// <summary>What a read's columns are, as far as the read itself says.</summary>
/// <param name="Tables">The tables it reads, as written.</param>
/// <param name="Columns">Each result column; <see langword="null"/> for one that isn't a column as it is.</param>
/// <param name="IsWhole">Whether it gives every column of one table, named as a read names them.</param>
internal sealed record ReadShape(IReadOnlyList<string> Tables, IReadOnlyList<SelectedColumn?> Columns, bool IsWhole);

/// <summary>What lowered tags do to a read.</summary>
/// <param name="Shown">The tags of the columns that show, by place.</param>
/// <param name="Unknown">The lowered columns that stay masked, because the source doesn't say that they are the ones.</param>
/// <param name="Due">The tables that changed since their edits were saved, with what changed.</param>
internal sealed record LoweredResult(IReadOnlyDictionary<int, Sensitivity> Shown, IReadOnlyList<string> Unknown, IReadOnlyList<(string Table, SourceReview Review)> Due)
{
    /// <summary>Nothing was lowered.</summary>
    public static LoweredResult None { get; } = new(new Dictionary<int, Sensitivity>(), [], []);

    /// <summary>Nothing shows, because the source can't say what the columns are.</summary>
    /// <param name="read">The read.</param>
    /// <param name="shape">Its shape.</param>
    /// <param name="edited">The edits of the tables it may name.</param>
    /// <returns>The result, with the lowered columns the read has.</returns>
    public static LoweredResult NotKnown(TableRead read, ReadShape shape, IReadOnlyList<EditedObject> edited)
    {
        var lowered = edited.SelectMany(each => each.Edits.Lowered).SelectMany(name => new[] { name, TableBuilder.NameOf(name) }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return None with { Unknown = [.. read.Table.Columns.Where((_, i) => shape.Columns[i] is { } column && lowered.Contains(column.Name)).Select(column => column.Name)] };
    }
}
