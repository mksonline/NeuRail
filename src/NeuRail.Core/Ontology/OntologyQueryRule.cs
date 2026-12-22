using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// QueryGuard's ontology check (R2.24, spec §5.5a), added through <see cref="QueryGuardOptions.Rules"/>: a query may
/// read only tables that are confirmed things and columns that are their confirmed details and links (drafts don't
/// count, FCH7407), and may join two things only when a confirmed link connects them (FCH7408). Tables match a thing's
/// <c>neurail.table</c>, with or without its schema; columns match a slot's <c>neurail.column</c>, or its name.
/// </summary>
public sealed class OntologyQueryRule : IQueryGuardRule
{
    // SQL words that never name a column where they stand.
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "IS", "NULL", "LIKE", "GLOB", "BETWEEN", "CASE", "WHEN", "THEN",
        "ELSE", "END", "AS", "ON", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "USING", "GROUP",
        "BY", "ORDER", "ASC", "DESC", "LIMIT", "OFFSET", "TOP", "DISTINCT", "ALL", "HAVING", "UNION", "EXCEPT", "INTERSECT",
        "WITH", "RECURSIVE", "VALUES", "EXISTS", "ANY", "SOME", "TRUE", "FALSE", "OVER", "PARTITION", "COLLATE", "ESCAPE",
        "APPLY", "INTERVAL", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP",
    };

    // Words SQL uses for types, date parts and clauses that a table may also use as column names (date, text, year, first):
    // checked as a column wherever a column can stand, and skipped elsewhere (CAST(x AS date), NULLS FIRST, 5 ROWS).
    private static readonly HashSet<string> SoftWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "PERCENT", "TIES", "FETCH", "NEXT", "FIRST", "LAST", "ROWS", "ROW", "ONLY", "NULLS", "RANGE", "PRECEDING", "FOLLOWING",
        "UNBOUNDED", "CURRENT", "NOCASE", "WINDOW", "FILTER", "WITHIN", "NOLOCK", "READUNCOMMITTED", "INT", "INTEGER", "BIGINT",
        "SMALLINT", "TINYINT", "DECIMAL", "NUMERIC", "FLOAT", "REAL", "DOUBLE", "PRECISION", "MONEY", "BIT", "CHAR", "VARCHAR",
        "NCHAR", "NVARCHAR", "TEXT", "NTEXT", "DATE", "TIME", "TIMESTAMP", "DATETIME", "DATETIME2", "SMALLDATETIME",
        "DATETIMEOFFSET", "UNIQUEIDENTIFIER", "BLOB", "BOOLEAN", "MAX", "YEAR", "QUARTER", "MONTH", "WEEK", "DAY", "DAYOFYEAR",
        "WEEKDAY", "HOUR", "MINUTE", "SECOND", "MILLISECOND", "YY", "YYYY", "QQ", "MM", "WK", "WW", "DD", "DW", "DY", "HH", "MI",
        "SS", "MS",
    };

    // Functions whose first argument is a type or a date part, not a column: CONVERT(int, x), DATEADD(day, 1, d).
    private static readonly HashSet<string> TypeFirst = new(StringComparer.OrdinalIgnoreCase)
    {
        "CONVERT", "TRY_CONVERT", "DATEPART", "DATENAME", "DATEADD", "DATEDIFF", "DATEDIFF_BIG", "DATETRUNC", "DATE_BUCKET", "EXTRACT",
    };

    // After these words or symbols, a word stands where a column can.
    private static readonly HashSet<string> BeforeColumn = new(StringComparer.OrdinalIgnoreCase)
    {
        ",", "(", "=", "==", "<", ">", "<=", ">=", "<>", "!=", "+", "-", "*", "/", "%", "||", "&", "|", "^", "~", "<<", ">>",
        "SELECT", "DISTINCT", "ALL", "WHERE", "AND", "OR", "NOT", "ON", "HAVING", "WHEN", "THEN", "ELSE", "CASE", "BY", "BETWEEN",
        "LIKE", "GLOB", "IN", "IS",
    };

    // After these, a ( opens a list or a subquery, not a function's arguments.
    private static readonly HashSet<string> NotFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "IN", "EXISTS", "ON", "AS", "FROM", "JOIN", "VALUES", "OVER", "AND", "OR", "NOT", "WHERE", "SELECT", "WHEN", "THEN",
        "ELSE", "HAVING", "BY", "UNION", "ALL", "ANY", "SOME", "WITH", "APPLY", "USING",
    };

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
    /// The columns a whole-table read may select: the confirmed details of the thing the table is, and the columns of
    /// its confirmed links, in the ontology's order.
    /// </summary>
    /// <param name="table">
    /// The table, with or without its schema, such as <c>dbo.orders</c>. In a document store, the file's whole path, and
    /// its sheet for a workbook, as <c>neurail.table</c> writes it.
    /// </param>
    /// <returns>The columns; <see langword="null"/> when the table isn't a confirmed thing of this source.</returns>
    public IReadOnlyList<string>? ConfirmedColumns(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return (_isFile ? FileThing(table) : Thing(table.Split('.'))) is { } thing ? [.. ColumnList(thing)] : null;
    }

    /// <inheritdoc />
    public IEnumerable<ValidationIssue> Check(QueryAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        var tokens = analysis.Tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        var read = Read(tokens);
        if (read.Refusals.Count > 0)
        {
            return [ValidationIssue.Error(IssueCodes.QueryOutsideOntology, read.Refusals[0], "Write a plain SELECT on confirmed things; name tables without quotes or parentheses.")];
        }

        var issues = new List<ValidationIssue>();
        var things = new List<string>();
        foreach (var table in read.Tables)
        {
            // A CTE counts only after it is defined: before that, the name is a real table (WITH a AS (… FROM b), b AS (…)).
            if (table.Name.Count == 1 && read.Ctes.TryGetValue(table.Name[0], out var defined) && defined < table.At)
            {
                table.Block.Aliases[table.Alias ?? table.Name[0]] = null;
                continue;
            }

            if (Thing(table.Name) is { } thing)
            {
                things.Add(thing);
                table.Block.Things.Add(thing);
                table.Block.Aliases[table.Alias ?? table.Name[^1]] = thing;
                table.Block.Aliases.TryAdd(table.Name[^1], thing);
            }
            else
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.QueryOutsideOntology,
                    $"The query reads {string.Join('.', table.Name)}, which isn't a confirmed thing of the ontology.",
                    "Confirm the thing on the Ontologies page or the Data Map first; drafts can't be read."));
            }
        }

        if (issues.Count > 0)
        {
            return issues;
        }

        // * reads every column, confirmed or not, so it is refused: the query must name confirmed details.
        if (HasStar(tokens))
        {
            return [ValidationIssue.Error(
                IssueCodes.QueryOutsideOntology,
                "The query reads every column (*), including ones the ontology hasn't confirmed.",
                "Name the confirmed details you need instead of *.")];
        }

        var allowed = things.Distinct(StringComparer.Ordinal).ToDictionary(thing => thing, Columns, StringComparer.Ordinal);
        foreach (var column in read.Columns)
        {
            if (!(column.Qualifier is null ? BareAllowed(column, allowed) : QualifiedAllowed(column, allowed)))
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.QueryOutsideOntology,
                    $"The query reads the column {(column.Qualifier is null ? column.Column : column.Qualifier + "." + column.Column)}, which isn't a confirmed detail or link of the ontology.",
                    "Read confirmed details only, or confirm this one first. Name a column a CTE or subquery gives with its alias, as t.total."));
                break;
            }
        }

        if (Unlinked(allowed.Keys.ToList()) is { } unlinked)
        {
            issues.Add(ValidationIssue.Error(
                IssueCodes.QueryUnconfirmedLink,
                $"The query joins {unlinked}, but no confirmed link connects them.",
                "Draw and confirm the link on the Data Map first; NeuRail joins things only on confirmed links."));
        }

        return issues;
    }

    // A name without a table: SQL looks for it in the query's own tables first, then outward. Where a level reads a real
    // table, the name must be a confirmed column of one of that level's things; a level that reads only CTEs and
    // subqueries passes it outward, since their columns were checked inside them. An output name (AS total) counts only
    // as an ORDER BY item of its own, where SQL takes it before a column.
    private static bool BareAllowed(ColumnRead column, Dictionary<string, HashSet<string>> allowed)
    {
        if (column.OrderItem && column.Block.Outputs.Contains(column.Column))
        {
            return true;
        }

        for (var block = column.Block; block is not null; block = block.Parent)
        {
            if (block.Things.Count > 0)
            {
                return block.Things.Any(thing => allowed[thing].Contains(column.Column));
            }
        }

        return true;
    }

    // t.column: t is the nearest table alias, CTE or subquery of that name, from the column's level outward.
    private static bool QualifiedAllowed(ColumnRead column, Dictionary<string, HashSet<string>> allowed)
    {
        for (var block = column.Block; block is not null; block = block.Parent)
        {
            if (block.Aliases.TryGetValue(column.Qualifier!, out var thing))
            {
                return thing is null || allowed[thing].Contains(column.Column);
            }
        }

        return false;
    }

    // A * that selects columns (SELECT *, t.*, a, *), not a product (a * b) nor COUNT(*).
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
                if (before?.Text != "(" || after?.Text != ")")
                {
                    return true;
                }
            }
        }

        return false;
    }

    private string? Thing(IReadOnlyList<string> name) => Thing(table => SameTable(table.Split('.'), name));

    // A file has no schema: jan.2026.csv isn't feb.2026.csv, though their last two parts agree.
    private string? FileThing(string file) => Thing(table => string.Equals(table, file, StringComparison.OrdinalIgnoreCase));

    private string? Thing(Func<string, bool> isTable) =>
        _document.Classes
            .Where(pair => pair.Value.IsConfirmed && (_source is null || string.Equals(pair.Value.Annotation(OntologyAnnotations.Source), _source, StringComparison.OrdinalIgnoreCase)))
            .Where(pair => pair.Value.Annotation(OntologyAnnotations.Table) is { } table && isTable(table))
            .Select(pair => pair.Key)
            .FirstOrDefault();

    // dbo.orders matches orders and dbo.orders; two schemas must agree.
    private static bool SameTable(IReadOnlyList<string> table, IReadOnlyList<string> query) =>
        string.Equals(table[^1], query[^1], StringComparison.OrdinalIgnoreCase)
        && (table.Count == 1 || query.Count == 1 || string.Equals(table[^2], query[^2], StringComparison.OrdinalIgnoreCase));

    // A thing's confirmed details by column, and the columns of its confirmed links (a link without a column has none).
    private HashSet<string> Columns(string thing) => new(ColumnList(thing), StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> ColumnList(string thing) =>
        _document.SlotNamesOf(thing).Where(name => _document.IsConfirmed(thing, name))
            .Select(name => (Name: name, Slot: _document.SlotOf(thing, name)!))
            .Where(each => !_document.IsLink(each.Slot) || each.Slot.Annotation(OntologyAnnotations.Column) is not null)
            .Select(each => each.Slot.Annotation(OntologyAnnotations.Column) ?? each.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    // The things must be connected by confirmed links, whichever way each link points.
    private string? Unlinked(List<string> things)
    {
        if (things.Count < 2)
        {
            return null;
        }

        var reached = new HashSet<string>(StringComparer.Ordinal) { things[0] };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var thing in things.Where(thing => !reached.Contains(thing)))
            {
                if (reached.Any(other => Linked(thing, other) || Linked(other, thing)))
                {
                    reached.Add(thing);
                    grew = true;
                }
            }
        }

        var left = things.Where(thing => !reached.Contains(thing)).ToList();
        return left.Count == 0 ? null : $"{string.Join(", ", reached)} and {string.Join(", ", left)}";
    }

    private bool Linked(string from, string to) =>
        _document.SlotNamesOf(from).Any(slot => _document.SlotOf(from, slot) is { Range: { } range } link && range == to && _document.IsLink(link) && _document.IsConfirmed(from, slot));

    // Reads the query as nested SELECT blocks: each block's tables (after FROM, JOIN and APPLY) and their aliases, its
    // subqueries' aliases, its output names, and its column references. CTEs count only from a leading WITH; anything
    // the reader can't place safely is refused (a CTE inside a subquery, a table in parentheses or in quotes).
    private static Reading Read(List<QueryToken> tokens)
    {
        var reading = new Reading();
        var parens = new Stack<Paren>();
        Block? current = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Text == "(")
            {
                var name = i > 0 && IsName(tokens[i - 1]) && !NotFunctions.Contains(tokens[i - 1].Text) ? tokens[i - 1].Value : null;
                var subquery = i + 1 < tokens.Count && (tokens[i + 1].Is("SELECT") || tokens[i + 1].Is("WITH"));
                parens.Push(new Paren(subquery ? null : name, reading.Derived.Contains(i), current));
                continue;
            }

            if (token.Text == ")")
            {
                if (parens.TryPop(out var paren))
                {
                    current = paren.Saved;
                    if (paren.Derived)
                    {
                        i = Derived(tokens, i + 1, current, reading) - 1;
                    }
                }

                continue;
            }

            if (token.Is("SELECT"))
            {
                current = new Block(parens.TryPeek(out var outer) ? outer.Saved : null, parens.Count);
                continue;
            }

            if (current is not null && token.Is("ORDER") && i + 1 < tokens.Count && tokens[i + 1].Is("BY") && parens.Count == current.Depth)
            {
                current.InOrderBy = true;
            }
            else if (current is not null && parens.Count == current.Depth && (token.Is("LIMIT") || token.Is("OFFSET") || token.Is("FETCH")))
            {
                current.InOrderBy = false;
            }

            var inFunction = parens.TryPeek(out var top) && top.Function is not null;
            if (token.Is("AS") && i + 1 < tokens.Count && tokens[i + 1].Text == "(")
            {
                // A CTE: name AS ( or name(a, b) AS (. Only a leading WITH defines them, never one inside a subquery.
                if (parens.Count > 0 || !tokens[0].Is("WITH"))
                {
                    reading.Refusals.Add("The query defines a CTE inside a subquery; with an ontology, put every CTE in the leading WITH.");
                }
                else if (i > 0 && IsName(tokens[i - 1]))
                {
                    reading.Ctes.TryAdd(tokens[i - 1].Value, i - 1);
                }
                else if (i > 0 && tokens[i - 1].Text == ")" && Cte(tokens, i - 1) is { } cte)
                {
                    reading.Ctes.TryAdd(cte.Name, cte.At);
                }

                continue;
            }

            if (token.Is("AS") && i + 1 < tokens.Count && IsName(tokens[i + 1]))
            {
                // A type in CAST(x AS date) names nothing; elsewhere AS gives an output name.
                if (!inFunction && current is not null)
                {
                    current.Outputs.Add(tokens[i + 1].Value);
                }

                i++;
                continue;
            }

            if ((token.Is("FROM") && !inFunction) || token.Is("JOIN") || token.Is("APPLY"))
            {
                i = Tables(tokens, i + 1, current, reading) - 1;
                continue;
            }

            if (current is null || !IsName(token) || Keywords.Contains(token.Text) || (i + 1 < tokens.Count && tokens[i + 1].Text == "("))
            {
                continue;
            }

            if (i + 2 < tokens.Count && tokens[i + 1].Text == "." && IsName(tokens[i + 2]))
            {
                reading.Columns.Add(new ColumnRead(token.Value, tokens[i + 2].Value, current, false));
                i += 2;
                while (i + 2 < tokens.Count && tokens[i + 1].Text == "." && IsName(tokens[i + 2]))
                {
                    i += 2;
                }

                continue;
            }

            if ((i > 0 && tokens[i - 1].Text == ".") || (SoftWords.Contains(token.Text) && !StandsAsColumn(tokens, i, top, inFunction)))
            {
                continue;
            }

            reading.Columns.Add(new ColumnRead(null, token.Value, current, current.InOrderBy && parens.Count == current.Depth && OrderItem(tokens, i)));
        }

        return reading;
    }

    // Whether a type, date-part or clause word stands where a column can: after a comparison, a comma, SELECT, WHERE and
    // the like, or after FROM inside EXTRACT(YEAR FROM day); not as CONVERT's or DATEADD's first argument, nor in a window
    // frame (UNBOUNDED PRECEDING, CURRENT ROW).
    private static bool StandsAsColumn(List<QueryToken> tokens, int i, Paren? paren, bool inFunction)
    {
        if (i == 0)
        {
            return false;
        }

        var before = tokens[i - 1];
        if (before.Text == "(" && paren?.Function is { } function && TypeFirst.Contains(function))
        {
            return false;
        }

        if ((tokens[i].Is("UNBOUNDED") || tokens[i].Is("CURRENT")) && i + 1 < tokens.Count
            && (tokens[i + 1].Is("PRECEDING") || tokens[i + 1].Is("FOLLOWING") || tokens[i + 1].Is("ROW")))
        {
            return false;
        }

        return BeforeColumn.Contains(before.Text) || (inFunction && before.Is("FROM"));
    }

    // An ORDER BY item that is only a name: ORDER BY total, or , total DESC.
    private static bool OrderItem(List<QueryToken> tokens, int i)
    {
        var before = tokens[i - 1];
        if (!(before.Is("BY") || before.Text == ","))
        {
            return false;
        }

        if (i + 1 >= tokens.Count)
        {
            return true;
        }

        var after = tokens[i + 1];
        return after.Text is "," or ")" or ";" || after.Is("ASC") || after.Is("DESC") || after.Is("LIMIT") || after.Is("OFFSET")
            || after.Is("FETCH") || after.Is("NULLS") || after.Is("COLLATE");
    }

    // A CTE with a column list, name(a, b) AS (…): the name before the list and where it stands.
    private static (string Name, int At)? Cte(List<QueryToken> tokens, int close)
    {
        var depth = 0;
        for (var i = close; i >= 0; i--)
        {
            depth += tokens[i].Text == ")" ? 1 : tokens[i].Text == "(" ? -1 : 0;
            if (depth != 0)
            {
                continue;
            }

            return i == 0 || !IsName(tokens[i - 1]) || Keywords.Contains(tokens[i - 1].Text) ? null : (tokens[i - 1].Value, i - 1);
        }

        return null;
    }

    // Reads "name [AS] [alias] [, …]" from a FROM, or one from a JOIN or APPLY; returns where it stopped. A subquery is
    // left for the main scan, which reads its alias when it closes; any other ( or a name in quotes is refused.
    private static int Tables(List<QueryToken> tokens, int at, Block? block, Reading reading)
    {
        while (at < tokens.Count)
        {
            if (tokens[at].Text == "(")
            {
                if (at + 1 < tokens.Count && (tokens[at + 1].Is("SELECT") || tokens[at + 1].Is("WITH")))
                {
                    reading.Derived.Add(at);
                }
                else
                {
                    reading.Refusals.Add("The query reads a table in parentheses; with an ontology, name each table plainly.");
                }

                return at;
            }

            if (tokens[at].Kind == QueryTokenKind.Text)
            {
                reading.Refusals.Add($"The query names a table in quotes ('{tokens[at].Value}'); with an ontology, name it plainly or in double quotes.");
                return at;
            }

            if (!IsName(tokens[at]) || Keywords.Contains(tokens[at].Text))
            {
                return at;
            }

            if (block is null)
            {
                reading.Refusals.Add("The query reads a table outside a SELECT.");
                return at;
            }

            var start = at;
            var name = new List<string> { tokens[at].Value };
            at++;
            while (at + 1 < tokens.Count && tokens[at].Text == "." && IsName(tokens[at + 1]))
            {
                name.Add(tokens[at + 1].Value);
                at += 2;
            }

            var alias = Alias(tokens, ref at);
            reading.Tables.Add(new TableRead(name, alias, start, block));
            if (at < tokens.Count && tokens[at].Is("WITH") && at + 1 < tokens.Count && tokens[at + 1].Text == "(")
            {
                // A table hint, WITH (NOLOCK): skip it.
                while (at < tokens.Count && tokens[at].Text != ")")
                {
                    at++;
                }

                at++;
            }

            if (at < tokens.Count && tokens[at].Text == ",")
            {
                at++;
                continue;
            }

            return at;
        }

        return at;
    }

    // After a subquery in FROM closes: its alias, an optional column list, and the rest of the FROM list.
    private static int Derived(List<QueryToken> tokens, int at, Block? block, Reading reading)
    {
        var alias = Alias(tokens, ref at);
        if (alias is null || block is null)
        {
            reading.Refusals.Add("A subquery in FROM needs an alias.");
            return at;
        }

        block.Aliases[alias] = null;
        if (at < tokens.Count && tokens[at].Text == "(")
        {
            while (at < tokens.Count && tokens[at].Text != ")")
            {
                at++;
            }

            at++;
        }

        return at < tokens.Count && tokens[at].Text == "," ? Tables(tokens, at + 1, block, reading) : at;
    }

    private static string? Alias(List<QueryToken> tokens, ref int at)
    {
        if (at + 1 < tokens.Count && tokens[at].Is("AS") && IsName(tokens[at + 1]))
        {
            at += 2;
            return tokens[at - 1].Value;
        }

        if (at < tokens.Count && IsName(tokens[at]) && !Keywords.Contains(tokens[at].Text) && !SoftWords.Contains(tokens[at].Text))
        {
            at++;
            return tokens[at - 1].Value;
        }

        return null;
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName;

    // One SELECT: its enclosing block, how deep its parentheses are, and what it reads and names.
    private sealed class Block(Block? parent, int depth)
    {
        public Block? Parent { get; } = parent;

        public int Depth { get; } = depth;

        // Alias or table name to its thing; null for a CTE or a subquery.
        public Dictionary<string, string?> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Things { get; } = [];

        public HashSet<string> Outputs { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool InOrderBy { get; set; }
    }

    private sealed record Paren(string? Function, bool Derived, Block? Saved);

    private sealed record TableRead(List<string> Name, string? Alias, int At, Block Block);

    private sealed record ColumnRead(string? Qualifier, string Column, Block Block, bool OrderItem);

    private sealed class Reading
    {
        public List<TableRead> Tables { get; } = [];

        public Dictionary<string, int> Ctes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<int> Derived { get; } = [];

        public List<ColumnRead> Columns { get; } = [];

        public List<string> Refusals { get; } = [];
    }
}
