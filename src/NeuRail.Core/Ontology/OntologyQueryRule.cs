using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// QueryGuard's ontology check (R2.24, spec §5.5a), added through <see cref="QueryGuardOptions.Rules"/>: a query may
/// read only tables that are confirmed things and columns that are their confirmed details and links (drafts don't
/// count, FCH7407), and may join two things only when a confirmed link connects them (FCH7408). Tables match a thing's
/// <c>neurail.table</c>, with or without its schema; columns match a slot's <c>neurail.column</c>, or its name.
/// A table stands for every confirmed thing on it. Reading it twice in one FROM needs a confirmed link between its rows,
/// such as an employee's manager (DEC-124).
/// </summary>
public sealed class OntologyQueryRule : IQueryGuardRule
{
    private readonly OntologyDocument _document;
    private readonly string? _source;
    private readonly bool _isFile;

    /// <summary>Creates the check for one ontology.</summary>
    /// <param name="document">The ontology the query must stay inside.</param>
    /// <param name="source">
    /// The source the query runs on, as <c>neurail.source</c> names it (a database credential's name); only that
    /// source's things count. <see langword="null"/> counts every thing.
    /// </param>
    public OntologyQueryRule(OntologyDocument document, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _source = source;
        _isFile = source is not null && References.ReferenceSyntax.Store.HasReferences(source);
    }

    /// <summary>
    /// The columns a whole-table read may select: the confirmed details of every confirmed thing on the table, and the
    /// columns of their confirmed links, each once, in the ontology's order.
    /// </summary>
    /// <param name="table">
    /// The table, with or without its schema, such as <c>dbo.orders</c>. In a document store, the file's whole path, and
    /// its sheet for a workbook, as <c>neurail.table</c> writes it.
    /// </param>
    /// <returns>The columns; <see langword="null"/> when the table isn't a confirmed thing of this source.</returns>
    public IReadOnlyList<string>? ConfirmedColumns(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return (_isFile ? FileThings(table) : Things(table.Split('.'))) is { } things
            ? [.. things.Names.SelectMany(ColumnList).Distinct(StringComparer.OrdinalIgnoreCase)]
            : null;
    }

    /// <summary>What a read for one thing selects from its table: that thing's confirmed columns only.</summary>
    /// <param name="table">The table or file, as <see cref="ConfirmedColumns"/> takes it.</param>
    /// <param name="thing">The thing's name.</param>
    /// <returns>The read; <see langword="null"/> when the thing isn't a confirmed thing of this source on that table.</returns>
    public OntologyThingRead? ReadOf(string table, string thing)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(thing);
        return (_isFile ? FileThings(table) : Things(table.Split('.'))) is { } things && things.Names.Contains(thing)
            ? new OntologyThingRead([.. ColumnList(thing)], _document.ValuesOf(thing) is not null)
            : null;
    }

    /// <inheritdoc />
    public IEnumerable<ValidationIssue> Check(QueryAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        var tokens = analysis.Tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();

        // * reads every column, confirmed or not, so it is refused: the query must name confirmed details.
        var star = HasStar(tokens);
        var read = OntologyQueryReader.Read(tokens);
        if (read.Refusals.Count > 0)
        {
            return [ValidationIssue.Error(IssueCodes.QueryOutsideOntology, read.Refusals[0], "Write a plain SELECT on confirmed things; name tables without quotes or parentheses.")];
        }

        var issues = new List<ValidationIssue>();
        var tables = new Dictionary<string, TableThings>(StringComparer.OrdinalIgnoreCase);
        var readers = new Dictionary<string, List<OntologyQueryReader.Block>>(StringComparer.OrdinalIgnoreCase);
        TableThings? twice = null;
        foreach (var table in read.Tables)
        {
            if (table.Name.Count == 1 && read.Ctes.TryGetValue(table.Name[0], out var defined))
            {
                // WITH a AS (… FROM b), b AS (…): SQLite reads the CTE there, SQL Server the real table.
                if (defined.At > table.At)
                {
                    return [ValidationIssue.Error(
                        IssueCodes.QueryOutsideOntology, $"The query reads {table.Name[0]} before it defines a CTE of that name, which databases read differently.", "Give the CTE another name.")];
                }

                // A server that tells case apart reads the real table.
                if (defined.Name != table.Name[0])
                {
                    return [ValidationIssue.Error(
                        IssueCodes.QueryOutsideOntology, $"The query defines {defined.Name} and reads {table.Name[0]}, which some databases take for two names.", $"Write {defined.Name} in both places.")];
                }

                if (!readers.TryGetValue(defined.Name, out var blocks))
                {
                    readers[defined.Name] = blocks = [];
                }

                blocks.Add(table.Block);
                table.Block.Aliases[table.Alias ?? table.Name[0]] = null;
                continue;
            }

            if (Things(table.Name) is { } found)
            {
                var things = tables.TryGetValue(found.Table, out var known) ? known : tables[found.Table] = found;
                if (table.Block.Tables.Contains(things) && !IsLinkedToItself(things))
                {
                    twice ??= things;
                }

                // With an alias, the table's own name means nothing here: customers.x then belongs to a query further out.
                table.Block.Tables.Add(things);
                table.Block.Aliases[table.Alias ?? table.Name[^1]] = things;
                table.Block.Own.Add((table.Name[^1], things));
            }
            else
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.QueryOutsideOntology,
                    $"The query reads {string.Join('.', table.Name)}, which isn't a confirmed thing of the ontology.",
                    FitsSeveral(table.Name)
                        ? "Write the table with its schema, such as dbo.orders: the ontology has several tables of that name."
                        : "Confirm the thing on the Ontologies page or the Data Map first; drafts can't be read."));
            }
        }

        if (issues.Count > 0)
        {
            return issues;
        }

        if (star)
        {
            return [ValidationIssue.Error(
                IssueCodes.QueryOutsideOntology,
                "The query reads every column (*), including ones the ontology hasn't confirmed.",
                "Name the confirmed details you need instead of *.")];
        }

        foreach (var column in read.Columns)
        {
            if (!(column.Literal && !NamesAColumn(column.Column)) && !(column.Qualifier is null ? BareAllowed(column, readers) : QualifiedAllowed(column, readers)))
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.QueryOutsideOntology,
                    $"The query reads the column {(column.Qualifier is null ? column.Column : column.Qualifier + "." + column.Column)}, which isn't a confirmed detail or link of the ontology.",
                    column.OrderItem && column.Block.Outputs.FirstOrDefault(name => string.Equals(name, column.Column, StringComparison.OrdinalIgnoreCase)) is { } output
                        ? $"Write {output} in ORDER BY as it is written after AS."
                        : "Read confirmed details only, or confirm this one first. Name a column a CTE or subquery gives with its alias, as t.total."));
                break;
            }
        }

        if (twice is not null)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.QueryUnconfirmedLink,
                $"The query joins {twice.Table} to itself, but no confirmed link connects {twice.Main} to itself.",
                $"Draw and confirm a link from {twice.Main} to itself on the Data Map first, such as an employee's manager; NeuRail joins rows only on confirmed links."));
        }

        if (Unlinked([.. tables.Values]) is { } unlinked)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.QueryUnconfirmedLink,
                $"The query joins {unlinked}, but no confirmed link connects them.",
                "Draw and confirm the link on the Data Map first; NeuRail joins things only on confirmed links."));
        }

        return issues;
    }

    // A name without a table: SQL looks for it in the query's own tables first, then outward. Where a level reads a real
    // table, the name must be a confirmed column of a thing on one of that level's tables; a level that reads only CTEs and
    // subqueries passes it outward, since their columns were checked inside them. An output name (AS total) counts only
    // as an ORDER BY item of its own, where SQL takes it before a column.
    private static bool BareAllowed(OntologyQueryReader.ColumnRead column, Dictionary<string, List<OntologyQueryReader.Block>> readers) =>
        (column.OrderItem && column.Block.Outputs.Contains(column.Column))
        || Outward(column.Block, readers, block => block.Tables.Count == 0 ? null : block.Tables.Any(table => table.Columns.Contains(column.Column)));

    // t.column: t is a table alias, CTE or subquery of that name, from the column's level outward. SQLite looks further out
    // when a CTE or subquery has no such column, a server that tells case apart when the name is written otherwise, and both
    // when the word taken for the alias is a clause's: then every other t it could reach must allow the column too.
    private static bool QualifiedAllowed(OntologyQueryReader.ColumnRead column, Dictionary<string, List<OntologyQueryReader.Block>> readers)
    {
        var found = false;
        return Outward(column.Block, readers, block =>
        {
            if (block.Own.Exists(own => string.Equals(own.Name, column.Qualifier, StringComparison.OrdinalIgnoreCase) && !own.Table.Columns.Contains(column.Column)))
            {
                return false;
            }

            if (!block.Aliases.TryGetValue(column.Qualifier!, out var table))
            {
                return null;
            }

            found = true;
            return table is null ? null
                : !table.Columns.Contains(column.Column) ? false
                : !block.Unsure.Contains(column.Qualifier!) && block.Names.TryGetValue(column.Qualifier!, out var written) && written == column.Qualifier ? true : null;
        }) && found;
    }

    // Asks each level a name can be looked for in, from its own outward, until one decides. SQLite looks on from a CTE's body
    // to the levels around each SELECT that reads the CTE, so they all count. A subquery in FROM doesn't see the tables beside
    // it (APPLY's does), so a yes from its own FROM doesn't end the search. True when none says no.
    private static bool Outward(OntologyQueryReader.Block start, Dictionary<string, List<OntologyQueryReader.Block>> readers, Func<OntologyQueryReader.Block, bool?> allows)
    {
        var seen = new HashSet<(OntologyQueryReader.Block, bool)>();
        var ahead = new Stack<(OntologyQueryReader.Block Block, bool Seen)>([(start, true)]);
        while (ahead.TryPop(out var level))
        {
            if (!seen.Add(level))
            {
                continue;
            }

            var decided = allows(level.Block);
            if (decided == false)
            {
                return false;
            }

            if (decided == true && level.Seen)
            {
                continue;
            }

            foreach (var next in Around(level.Block, readers))
            {
                ahead.Push(next);
            }
        }

        return true;
    }

    // The level around a block, and whether the block surely sees its tables; for a CTE's body, the levels around each block
    // that reads the CTE.
    private static IEnumerable<(OntologyQueryReader.Block Block, bool Seen)> Around(OntologyQueryReader.Block block, Dictionary<string, List<OntologyQueryReader.Block>> readers)
    {
        var found = new List<(OntologyQueryReader.Block, bool)>();
        var ctes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ahead = new Stack<OntologyQueryReader.Block>([block]);
        while (ahead.TryPop(out var each))
        {
            if (each.Parent is { } parent)
            {
                found.Add((parent, !each.IsDerived));
            }
            else if (each.Cte is { } cte && ctes.Add(cte) && readers.TryGetValue(cte, out var blocks))
            {
                blocks.ForEach(ahead.Push);
            }
        }

        return found;
    }

    // TRUE and FALSE are values in SQLite, unless the table has a column of that name, which then wins.
    private bool NamesAColumn(string word) =>
        _document.Classes.Keys.SelectMany(thing => _document.SlotNamesOf(thing).Select(name => _document.SlotOf(thing, name)?.Annotation(OntologyAnnotations.Column) ?? name))
            .Contains(word, StringComparer.OrdinalIgnoreCase);

    // A * that selects columns (SELECT *, t.*, a, *), not a product (a * b) nor COUNT(*). CHECKSUM(*) reads every column.
    private static bool HasStar(List<QueryToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text != "*")
            {
                continue;
            }

            var before = i > 0 ? tokens[i - 1] : null;
            var after = i + 1 < tokens.Count ? tokens[i + 1] : null;
            if (before is null || before.Text is "," or "." || before.Is("SELECT") || before.Is("DISTINCT") || before.Is("ALL")
                || after is null || after.Text == "," || after.Is("FROM"))
            {
                return true;
            }

            if (before.Text == "(" && (after.Text != ")" || i < 2 || !(tokens[i - 2].Is("COUNT") || tokens[i - 2].Is("COUNT_BIG"))))
            {
                return true;
            }
        }

        return false;
    }

    private TableThings? Things(IReadOnlyList<string> name) => Things(string.Join('.', name), table => SameTable(table.Split('.'), name));

    // A file has no schema: jan.2026.csv isn't feb.2026.csv, though their last two parts agree.
    private TableThings? FileThings(string file) => Things(file, table => string.Equals(table, file, StringComparison.OrdinalIgnoreCase));

    // Every confirmed thing on one table. "orders" fits both dbo.orders and old.orders, which are two tables, and only the
    // database knows which one it reads: unless a confirmed thing's table is written like the query, it is refused, also
    // when just one of them is confirmed, so one table's confirmed column can't open the other's draft.
    private TableThings? Things(string written, Func<string, bool> isTable)
    {
        var matches = Tables(isTable);
        var confirmed = matches.Where(each => _document.Classes[each.Name].IsConfirmed).ToList();
        var table = confirmed.Find(each => string.Equals(each.Table, written, StringComparison.OrdinalIgnoreCase)).Table
            ?? (matches.DistinctBy(each => each.Table, StringComparer.OrdinalIgnoreCase).Count() == 1 ? matches[0].Table : null);
        var names = confirmed.Where(each => string.Equals(each.Table, table, StringComparison.OrdinalIgnoreCase)).Select(each => each.Name).ToList();
        return names.Count == 0 ? null : new TableThings(
            table!,
            names,
            names.Find(name => _document.ValuesOf(name) is null) ?? names[0],
            names.SelectMany(ColumnList).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private bool FitsSeveral(IReadOnlyList<string> name) =>
        Tables(table => SameTable(table.Split('.'), name)).DistinctBy(each => each.Table, StringComparer.OrdinalIgnoreCase).Count() > 1;

    // The things of this source, drafts too, whose table fits.
    private List<(string Name, string Table)> Tables(Func<string, bool> isTable) =>
    [
        .. _document.Classes.Where(pair => IsHere(pair.Value))
            .Select(pair => (Name: pair.Key, Table: pair.Value.Annotation(OntologyAnnotations.Table)!))
            .Where(each => each.Table is not null && isTable(each.Table)),
    ];

    // Only things of the source the query runs on.
    private bool IsHere(OntologyClass thing) =>
        (_source is null || string.Equals(thing.Annotation(OntologyAnnotations.Source), _source, StringComparison.OrdinalIgnoreCase));

    // dbo.orders matches orders and dbo.orders; two schemas must agree.
    private static bool SameTable(IReadOnlyList<string> table, IReadOnlyList<string> query) =>
        string.Equals(table[^1], query[^1], StringComparison.OrdinalIgnoreCase)
        && (table.Count == 1 || query.Count == 1 || string.Equals(table[^2], query[^2], StringComparison.OrdinalIgnoreCase));

    // A thing's confirmed details by column, and the columns of its confirmed links (a link without a column has none).
    // A thing made from a column has that column only, whatever else a document with errors gives it.
    private IEnumerable<string> ColumnList(string thing) =>
        _document.SlotNamesOf(thing)
            .Select(name => (Name: name, Slot: _document.SlotOf(thing, name)!))
            .Where(each => each.Slot is not null && _document.IsConfirmed(each.Slot))
            .Where(each => !_document.IsLink(each.Slot) || each.Slot.Annotation(OntologyAnnotations.Column) is not null)
            .Select(each => each.Slot.Annotation(OntologyAnnotations.Column) ?? each.Name)
            .Where(column => _document.ValuesOf(thing) is not { } only || string.Equals(column, only, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    // A row joins another row of its table only on a link between rows. A link to a thing made from a column, such as an
    // employee's designation, says nothing about two employees.
    private bool IsLinkedToItself(TableThings table)
    {
        var rows = table.Names.Where(name => _document.ValuesOf(name) is null).ToHashSet(StringComparer.Ordinal);
        return rows.SelectMany(LinkedFrom).Any(rows.Contains);
    }

    // The tables must be connected by confirmed links between their things, whichever way each link points.
    private string? Unlinked(List<TableThings> tables)
    {
        if (tables.Count < 2)
        {
            return null;
        }

        var linked = tables.ToDictionary(table => table, table => table.Names.SelectMany(LinkedFrom).ToHashSet(StringComparer.Ordinal));
        bool AreLinked(TableThings a, TableThings b) => linked[a].Overlaps(b.Names) || linked[b].Overlaps(a.Names);
        var reached = new List<TableThings> { tables[0] };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var table in tables.Where(table => !reached.Contains(table) && reached.Any(other => AreLinked(table, other))).ToList())
            {
                reached.Add(table);
                grew = true;
            }
        }

        var left = tables.Where(table => !reached.Contains(table)).ToList();
        return left.Count == 0 ? null : $"{string.Join(", ", reached.Select(table => table.Main))} and {string.Join(", ", left.Select(table => table.Main))}";
    }

    // The things a confirmed thing's confirmed links point to.
    private IEnumerable<string> LinkedFrom(string thing) =>
        _document.SlotNamesOf(thing).Select(name => _document.SlotOf(thing, name))
            .Where(slot => slot is not null && _document.IsLink(slot) && _document.IsConfirmed(slot))
            .Select(slot => slot!.Range!);

    // The confirmed things on one table, the one its rows are (or the first), and the columns they allow together.
    // A class, so two reads of one table are one object.
    internal sealed class TableThings(string table, IReadOnlyList<string> names, string main, HashSet<string> columns)
    {
        public string Table { get; } = table;

        public IReadOnlyList<string> Names { get; } = names;

        public string Main { get; } = main;

        public HashSet<string> Columns { get; } = columns;
    }
}

/// <summary>What a read for one thing takes from its table (<see cref="OntologyQueryRule.ReadOf"/>).</summary>
/// <param name="Columns">The thing's confirmed columns; empty when it has none.</param>
/// <param name="Distinct">Whether the thing is made from a column, so the read gives each non-empty value once.</param>
public sealed record OntologyThingRead(IReadOnlyList<string> Columns, bool Distinct);
