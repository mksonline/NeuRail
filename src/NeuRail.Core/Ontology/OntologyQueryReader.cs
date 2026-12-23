namespace NeuRail.Core.Ontology;

/// <summary>
/// Reads a query's tokens for <see cref="OntologyQueryRule"/> as nested SELECT blocks: each block's tables (after FROM,
/// JOIN, APPLY and the commas between them) and their aliases, its subqueries' aliases, its output names, and its column
/// references. CTEs count only from a leading WITH. Aliases and CTE names are plain ones, which no engine mixes up. Every name is placed, or the query is refused (DEC-130): a dot, a
/// table, a repeated alias or a join it can't place never passes unseen.
/// </summary>
internal static class OntologyQueryReader
{
    // Words both SQLite and SQL Server reserve: outside quotes, none of them can be a column.
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "IS", "NULL", "BETWEEN", "CASE", "WHEN", "THEN", "ELSE", "AS", "ON",
        "JOIN", "GROUP", "ORDER", "DISTINCT", "ALL", "HAVING", "UNION", "EXCEPT", "INTERSECT", "VALUES", "EXISTS", "COLLATE",
        "ESCAPE", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP",
    };

    // Words SQL uses for clauses, types and date parts that one of the engines also takes as a column's name (date, left,
    // top, limit): checked as a column wherever a column can stand, and skipped elsewhere (CAST(x AS date), LEFT JOIN).
    private static readonly HashSet<string> SoftWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "LIKE", "GLOB", "END", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "USING", "BY", "ASC", "DESC", "LIMIT",
        "OFFSET", "TOP", "WITH", "RECURSIVE", "ANY", "SOME", "TRUE", "FALSE", "OVER", "PARTITION", "APPLY", "INTERVAL",
        "PERCENT", "TIES", "FETCH", "NEXT", "FIRST", "LAST", "ROWS", "ROW", "ONLY", "NULLS", "RANGE", "PRECEDING", "FOLLOWING",
        "UNBOUNDED", "CURRENT", "NOCASE", "WINDOW", "FILTER", "WITHIN", "NOLOCK", "READUNCOMMITTED", "INT", "INTEGER", "BIGINT",
        "SMALLINT", "TINYINT", "DECIMAL", "NUMERIC", "FLOAT", "REAL", "DOUBLE", "PRECISION", "MONEY", "BIT", "CHAR", "VARCHAR",
        "NCHAR", "NVARCHAR", "TEXT", "NTEXT", "DATE", "TIME", "TIMESTAMP", "DATETIME", "DATETIME2", "SMALLDATETIME",
        "DATETIMEOFFSET", "UNIQUEIDENTIFIER", "BLOB", "BOOLEAN", "MAX", "YEAR", "QUARTER", "MONTH", "WEEK", "DAY", "DAYOFYEAR",
        "WEEKDAY", "HOUR", "MINUTE", "SECOND", "MILLISECOND", "YY", "YYYY", "QQ", "MM", "WK", "WW", "DD", "DW", "DY", "HH", "MI",
        "SS", "MS",
    };

    // The words of a join, which go on after a table in FROM, so they aren't its alias (unless a comma follows).
    private static readonly HashSet<string> AfterTable = new(StringComparer.OrdinalIgnoreCase)
    {
        "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS",
    };

    // Functions whose first argument is a type or a date part, not a column: CONVERT(int, x), DATEADD(day, 1, d).
    private static readonly HashSet<string> TypeFirst = new(StringComparer.OrdinalIgnoreCase)
    {
        "CONVERT", "TRY_CONVERT", "DATEPART", "DATENAME", "DATEADD", "DATEDIFF", "DATEDIFF_BIG", "DATETRUNC", "DATE_BUCKET", "EXTRACT",
    };

    // Functions that write FROM between their arguments: TRIM('x' FROM name), EXTRACT(YEAR FROM day).
    private static readonly HashSet<string> FromInside = new(StringComparer.OrdinalIgnoreCase) { "EXTRACT", "TRIM", "SUBSTRING" };

    // After these words, and after any operator, a word stands where a column can.
    private static readonly HashSet<string> BeforeColumn = new(StringComparer.OrdinalIgnoreCase)
    {
        ",", "(", "SELECT", "DISTINCT", "ALL", "WHERE", "AND", "OR", "NOT", "ON", "HAVING", "WHEN", "THEN", "ELSE", "CASE", "BY",
        "BETWEEN", "LIKE", "GLOB", "IN", "IS", "ESCAPE",
    };

    // After these, a ( opens a list or a subquery, not a function's arguments.
    private static readonly HashSet<string> NotFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "IN", "EXISTS", "ON", "AS", "FROM", "JOIN", "VALUES", "OVER", "AND", "OR", "NOT", "WHERE", "SELECT", "WHEN", "THEN",
        "ELSE", "HAVING", "BY", "UNION", "ALL", "ANY", "SOME", "WITH", "APPLY", "USING", "DISTINCT", "CASE", "BETWEEN", "TOP",
        "EXCEPT", "INTERSECT", "LIMIT", "OFFSET", "ESCAPE", "IS", "RECURSIVE", "MATERIALIZED",
    };

    /// <summary>Reads a query.</summary>
    /// <param name="tokens">Its tokens, without comments.</param>
    /// <returns>What it reads, or why it is refused.</returns>
    public static Reading Read(List<QueryToken> tokens)
    {
        var reading = new Reading();
        if (Untraced(tokens) is { } untraced)
        {
            reading.Refusals.Add(untraced);
            return reading;
        }

        var parens = new Stack<Paren>();
        Block? current = null;
        string? cteBody = null;
        var selected = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            // SQLite reads $name::more(…) as one parameter, whatever stands inside.
            if (token.Text is "(" or ":" && i > 0 && tokens[i - 1].Kind == QueryTokenKind.Parameter)
            {
                reading.Refusals.Add($"The query has {token.Text} right after the parameter {tokens[i - 1].Text}, which the ontology can't check.");
            }

            if (token.Text == "(")
            {
                var name = i > 0 && IsName(tokens[i - 1]) && !NotFunctions.Contains(tokens[i - 1].Text) ? tokens[i - 1].Value : null;
                var subquery = i + 1 < tokens.Count && (tokens[i + 1].Is("SELECT") || tokens[i + 1].Is("WITH"));
                parens.Push(new Paren(subquery ? null : name, reading.Derived.Contains(i), current, i > 0 && tokens[i - 1].Is("OVER")));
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

            // VALUES can stand for a SELECT, and its names are looked for the same way: AS (VALUES (phone)).
            if (token.Is("SELECT") || token.Is("VALUES"))
            {
                // A SELECT makes its parentheses a query, however they started: DISTINCT (VALUES (0) UNION SELECT … FROM t).
                if (parens.TryPop(out var outer))
                {
                    parens.Push(outer with { Function = null });
                }

                selected |= parens.Count == 0;
                current = new Block(outer?.Saved, parens.Count, selected ? null : cteBody, outer is { Derived: true });
                continue;
            }

            Clause(tokens, i, current, parens.Count);
            var inFunction = parens.TryPeek(out var top) && top.Function is not null;
            if (token.Is("AS") && Body(tokens, i + 1) is { } body)
            {
                // A CTE: name AS ( or name(a, b) AS (, with SQLite's [NOT] MATERIALIZED before the (. Only a leading WITH defines them, never one inside a subquery; after
                // the SELECT, name AS ( is a window (WINDOW w AS (…)), which names no table.
                if (parens.Count > 0 || !tokens[0].Is("WITH"))
                {
                    reading.Refusals.Add("The query defines a CTE inside a subquery; with an ontology, put every CTE in the leading WITH.");
                }
                else if (!selected && i > 0 && IsName(tokens[i - 1]))
                {
                    cteBody = Define(tokens[i - 1].Value, i - 1, reading);
                }
                else if (!selected && i > 0 && tokens[i - 1].Text == ")" && Cte(tokens, i - 1) is { } cte)
                {
                    cteBody = Define(cte.Name, cte.At, reading);
                }
                else if (!selected)
                {
                    reading.Refusals.Add("The query names a CTE in a way the ontology can't check; use plain letters, digits and _.");
                }

                i = body - 1;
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

            // SQLite reads x IN payments as every row of that table.
            if (token.Is("IN") && i + 1 < tokens.Count && tokens[i + 1].Text != "(")
            {
                reading.Refusals.Add("The query reads a table after IN; with an ontology, write IN (SELECT column FROM table).");
                continue;
            }

            // USING compares a column it names once, also as text ('phone'), and takes it from either table.
            if (token.Is("USING") && i + 1 < tokens.Count && tokens[i + 1].Text == "(")
            {
                reading.Refusals.Add("The query joins with USING, which compares columns of both tables; with an ontology, write the columns after ON.");
                continue;
            }

            if (token.Is("NATURAL") && JoinFollows(tokens, i))
            {
                reading.Refusals.Add("The query has a NATURAL JOIN, which compares columns it doesn't name; with an ontology, write the columns after ON.");
                continue;
            }

            if (StartsTables(tokens, i, current, parens.Count, top?.Function))
            {
                if (token.Is("FROM") && current is not null)
                {
                    current.InFrom = true;
                }

                i = Tables(tokens, i + 1, current, reading) - 1;
                continue;
            }

            // Every dot inside a name is read with the name, and t.* is the star's own check, so any other dot is a name in
            // pieces the check can't see. $identity and $rowguid read a column they don't name; a NUL ends the query for SQLite.
            if ((token.Text == "." && !(i + 1 < tokens.Count && tokens[i + 1].Text == "*"))
                || (token.Kind == QueryTokenKind.Operator && token.Text is ['$', _, ..] or ['\0', ..]))
            {
                reading.Refusals.Add("The query names a column in a way the ontology can't check; write it as table.column.");
                continue;
            }

            if (current is null || !IsName(token) || Reserved.Contains(token.Text) || (i + 1 < tokens.Count && tokens[i + 1].Text == "("))
            {
                continue;
            }

            if (i + 2 < tokens.Count && tokens[i + 1].Text == "." && IsName(tokens[i + 2]))
            {
                reading.Columns.Add(new ColumnRead(token.Value, tokens[i + 2].Value, current, false, false));
                i += 2;
                continue;
            }

            if (SoftWords.Contains(token.Text) && !StandsAsColumn(tokens, i, top))
            {
                continue;
            }

            reading.Columns.Add(new ColumnRead(
                null, token.Value, current, current.InOrderBy && parens.Count == current.Depth && OrderItem(tokens, i), token.Is("TRUE") || token.Is("FALSE")));
        }

        // Some collations take Größen for Grossen, so beside another table such a name needs an alias.
        if (reading.Named > 1 && reading.Unplain is { } unplain)
        {
            reading.Refusals.Add($"The query reads {unplain} beside another table; with an ontology, give it an alias in plain letters.");
        }

        return reading;
    }

    // Follows a block's clauses: where its ORDER BY is, and where its FROM ends.
    private static void Clause(List<QueryToken> tokens, int i, Block? block, int depth)
    {
        if (block is null || depth != block.Depth)
        {
            return;
        }

        var token = tokens[i];
        if (token.Is("ORDER") && i + 1 < tokens.Count && tokens[i + 1].Is("BY"))
        {
            block.InOrderBy = true;
        }
        else if ((token.Is("LIMIT") || token.Is("OFFSET") || token.Is("FETCH")) && !StandsAsColumn(tokens, i, null))
        {
            block.InOrderBy = false;
        }

        // LIMIT 5, 10 has a comma of its own; SQL Server also takes limit as a table's alias, which no number follows.
        if (token.Is("WHERE") || token.Is("GROUP") || token.Is("HAVING") || token.Is("ORDER") || token.Is("UNION") || token.Is("EXCEPT") || token.Is("INTERSECT")
            || (token.Is("LIMIT") && i + 1 < tokens.Count && tokens[i + 1].Kind is QueryTokenKind.Number or QueryTokenKind.Parameter))
        {
            block.InFrom = false;
        }
    }

    // Whether tables follow: after FROM (not TRIM's, nor IS DISTINCT FROM's), JOIN, CROSS or OUTER APPLY, and each comma of a
    // FROM, also the one after a join's ON (a JOIN b ON …, c).
    private static bool StartsTables(List<QueryToken> tokens, int i, Block? block, int depth, string? function)
    {
        var token = tokens[i];
        var before = i > 0 ? tokens[i - 1] : null;
        return token.Is("FROM") ? !(function is not null && FromInside.Contains(function)) && before?.Is("DISTINCT") != true
            : token.Is("JOIN") || (token.Is("APPLY") && (before?.Is("CROSS") == true || before?.Is("OUTER") == true))
                || (token.Text == "," && block is { InFrom: true } && depth == block.Depth);
    }

    // NATURAL [LEFT|INNER|…] [OUTER] JOIN.
    private static bool JoinFollows(List<QueryToken> tokens, int i)
    {
        for (i++; i < tokens.Count && (tokens[i].Is("LEFT") || tokens[i].Is("RIGHT") || tokens[i].Is("FULL") || tokens[i].Is("INNER") || tokens[i].Is("CROSS") || tokens[i].Is("OUTER")); i++)
        {
        }

        return i < tokens.Count && tokens[i].Is("JOIN");
    }

    // Whether a soft word stands where a column can: after a comparison, a comma, SELECT, TOP 5, WHERE and the like, or after
    // FROM inside EXTRACT(YEAR FROM day) and IS DISTINCT FROM; not as CONVERT's or DATEADD's first argument, nor as a word of
    // a window (PARTITION BY, UNBOUNDED PRECEDING, CURRENT ROW).
    private static bool StandsAsColumn(List<QueryToken> tokens, int i, Paren? paren)
    {
        if (i == 0)
        {
            return false;
        }

        var token = tokens[i];
        var before = tokens[i - 1];
        var after = i + 1 < tokens.Count ? tokens[i + 1] : null;
        if (before.Text == "(" && paren?.Function is { } function && TypeFirst.Contains(function) && (after?.Text is "," or "(" || after?.Is("FROM") == true))
        {
            return false;
        }

        if (paren is { Over: true }
            && ((token.Is("PARTITION") && before.Text == "(" && after?.Is("BY") == true)
                || ((token.Is("UNBOUNDED") || token.Is("CURRENT")) && (before.Is("BETWEEN") || before.Is("AND"))
                    && (after?.Is("PRECEDING") == true || after?.Is("FOLLOWING") == true || after?.Is("ROW") == true))))
        {
            return false;
        }

        // SELECT TOP 5 x: the clause's own words, then x.
        if (token.Is("TOP") && after?.Kind is QueryTokenKind.Number or QueryTokenKind.Parameter)
        {
            return false;
        }

        if (AfterTop(tokens, i))
        {
            return !token.Is("PERCENT") && !(token.Is("WITH") && after?.Is("TIES") == true);
        }

        // name NOT LIKE 'x' compares; NOT like is a column.
        if (before.Is("NOT") && (token.Is("LIKE") || token.Is("GLOB")))
        {
            return i < 2 || EndsBeforeColumn(tokens[i - 2]);
        }

        return EndsBeforeColumn(before);
    }

    private static bool EndsBeforeColumn(QueryToken before) => before.Kind == QueryTokenKind.Operator || BeforeColumn.Contains(before.Text) || before.Is("FROM");

    // Whether the token comes right after TOP 5, TOP (5), TOP 5 PERCENT or TOP 5 WITH TIES.
    private static bool AfterTop(List<QueryToken> tokens, int i)
    {
        var at = i - 1;
        if (at > 0 && tokens[at].Is("TIES") && tokens[at - 1].Is("WITH"))
        {
            at -= 2;
        }

        if (at >= 0 && tokens[at].Is("PERCENT"))
        {
            at--;
        }

        if (at >= 0 && tokens[at].Text == ")")
        {
            for (var depth = 0; at >= 0; at--)
            {
                depth += tokens[at].Text == ")" ? 1 : tokens[at].Text == "(" ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }
        }
        else if (at < 0 || tokens[at].Kind is not (QueryTokenKind.Number or QueryTokenKind.Parameter))
        {
            return false;
        }

        return at > 0 && tokens[at - 1].Is("TOP");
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

    // Where a CTE's ( stands after AS, past [NOT] MATERIALIZED; null when none follows.
    private static int? Body(List<QueryToken> tokens, int at)
    {
        if (at + 1 < tokens.Count && tokens[at].Is("NOT") && tokens[at + 1].Is("MATERIALIZED"))
        {
            at++;
        }

        if (at < tokens.Count && tokens[at].Is("MATERIALIZED"))
        {
            at++;
        }

        return at < tokens.Count && tokens[at].Text == "(" ? at : null;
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

            return i == 0 || !IsName(tokens[i - 1]) || Reserved.Contains(tokens[i - 1].Text) ? null : (tokens[i - 1].Value, i - 1);
        }

        return null;
    }

    // Reads "name [AS] [alias] [, …]" from a FROM, or one from a JOIN or APPLY; returns where it stopped. A subquery is
    // left for the main scan, which reads its alias when it closes; anything else that isn't a plain name is refused.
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

            if (!IsName(tokens[at]) || Reserved.Contains(tokens[at].Text))
            {
                reading.Refusals.Add("The query reads a table the ontology can't check; name each table plainly.");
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
            if (alias is not null && !tokens[at - 2].Is("AS"))
            {
                block.Unsure.Add(alias);
            }

            if (NamesOtherwise(tokens, at, alias))
            {
                reading.Refusals.Add($"The query names the table {name[^1]} in a way the ontology can't check; write its alias plainly after AS.");
                return at;
            }

            Name(block, alias, name[^1], reading);
            reading.Tables.Add(new TableRead(name, alias, start, block));
            // Hints in parentheses are words, with or without WITH. A number there picks an index, and anything else calls the
            // table as a function: customers('text') searches every column of a full-text table.
            var hints = at < tokens.Count && tokens[at].Is("WITH") ? at + 1 : at;
            if (hints + 1 < tokens.Count && tokens[hints].Text == "(" && tokens[hints + 1].Kind != QueryTokenKind.Word)
            {
                reading.Refusals.Add($"The query reads {name[^1]} by a number or as a function; with an ontology, name the table plainly.");
                return at;
            }

            if (at < tokens.Count && tokens[at].Is("WITH") && at + 1 < tokens.Count && tokens[at + 1].Text == "(")
            {
                // A table hint, WITH (NOLOCK): skip it.
                at = AfterClose(tokens, at);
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

    // What tells of a column without naming it: rows read by an index a query picks come in that index's order, and the text
    // that match('…', name) or name MATCH '…' searches for can name another column.
    private static string? Untraced(List<QueryToken> tokens)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (PicksIndex(tokens, i))
            {
                return "The query picks an index, whose order can tell of a column the ontology hasn't confirmed; leave the hint out.";
            }

            if (CallsMatch(tokens, i) || ComparesWithMatch(tokens, i))
            {
                return "The query uses MATCH, whose text can search a column the ontology hasn't confirmed; compare with = or LIKE.";
            }
        }

        return null;
    }

    // INDEXED BY for SQLite; FORCESEEK(…), INDEX(…) and INDEX = … for SQL Server.
    private static bool PicksIndex(List<QueryToken> tokens, int at)
    {
        var (token, next) = (tokens[at], tokens[at + 1]);
        if (token.Is("INDEXED"))
        {
            return next.Is("BY");
        }

        if (token.Is("FORCESEEK"))
        {
            return next.Text == "(";
        }

        return token.Is("INDEX") && next.Text is "(" or "=" && !IsNoIndex(tokens, at + 1);
    }

    // match('…', name), also with the function's name quoted.
    private static bool CallsMatch(List<QueryToken> tokens, int at) =>
        IsName(tokens[at]) && tokens[at].Value.Equals("MATCH", StringComparison.OrdinalIgnoreCase) && tokens[at + 1].Text == "(";

    // name MATCH '…', and not a column or an alias named match.
    private static bool ComparesWithMatch(List<QueryToken> tokens, int at) =>
        tokens[at].Is("MATCH") && at > 0 && EndsValue(tokens[at - 1]) && IsValue(tokens[at + 1]);

    // Whether an operator can follow: a name, a value or a closing parenthesis, or the NOT of NOT MATCH.
    private static bool EndsValue(QueryToken token) => token.Text == ")" || token.Is("NOT") || IsValue(token);

    private static bool IsValue(QueryToken token) =>
        token.Kind is QueryTokenKind.Text or QueryTokenKind.Parameter or QueryTokenKind.Number || (IsName(token) && !Reserved.Contains(token.Text));

    // INDEX(0) and INDEX = 0 ask for the table itself.
    private static bool IsNoIndex(List<QueryToken> tokens, int at) =>
        at + 2 < tokens.Count && tokens[at + 1].Text == "0" && (tokens[at + 2].Text == ")" || (tokens[at].Text == "=" && tokens[at + 2].Text == ","));

    // Whether a table's alias stands in a way only one engine reads: 'c' is one for SQLite, and limit (…) is one with a hint
    // for SQL Server.
    private static bool NamesOtherwise(List<QueryToken> tokens, int at, string? alias)
    {
        if (at >= tokens.Count)
        {
            return false;
        }

        var limit = tokens[at].Is("LIMIT") && at + 1 < tokens.Count && tokens[at + 1].Text == "(";
        return tokens[at].Kind == QueryTokenKind.Text || (alias is null && (limit || tokens[at].Is("AS")));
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

        Name(block, alias, alias, reading);
        block.Aliases[alias] = null;
        if (at < tokens.Count && tokens[at].Text == "(")
        {
            at = AfterClose(tokens, at);
        }

        return at < tokens.Count && tokens[at].Text == "," ? Tables(tokens, at + 1, block, reading) : at;
    }

    // After the parentheses that open at or after a token, with the ones inside them: WITH (INDEX(0)).
    private static int AfterClose(List<QueryToken> tokens, int at)
    {
        for (var depth = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Text == "(")
            {
                depth++;
            }
            else if (tokens[at].Text == ")" && --depth == 0)
            {
                return at + 1;
            }
        }

        return at;
    }

    // Engines and collations differ in which names they take for the same: É and é, a full-width c and c, "c " and c.
    private static bool IsPlain(string name) => name.Length > 0 && name[0] != ' ' && name[^1] != ' ' && name.All(c => c is >= ' ' and <= '~');

    private static string Define(string name, int at, Reading reading)
    {
        if (!IsPlain(name))
        {
            reading.Refusals.Add($"The query names a CTE {name}; with an ontology, use plain letters, digits and _.");
        }

        reading.Ctes.TryAdd(name, (name, at));
        return name;
    }

    // Two tables of one FROM under one name: engines differ in which one x.column reads.
    private static void Name(Block block, string? alias, string table, Reading reading)
    {
        var name = alias ?? table;
        reading.Named++;
        if (!IsPlain(name))
        {
            if (alias is not null)
            {
                reading.Refusals.Add($"The query uses the alias {alias}; with an ontology, use plain letters, digits and _.");
            }

            reading.Unplain ??= name;
        }

        if (!block.Names.Add(name))
        {
            reading.Refusals.Add($"The query gives two tables the name {name}; with an ontology, give each its own alias.");
        }
    }

    private static string? Alias(List<QueryToken> tokens, ref int at)
    {
        if (at + 1 < tokens.Count && tokens[at].Is("AS") && IsName(tokens[at + 1]))
        {
            at += 2;
            return tokens[at - 1].Value;
        }

        if (at < tokens.Count && IsName(tokens[at]) && !Reserved.Contains(tokens[at].Text)
            && (!GoesOn(tokens, at) || (at + 1 < tokens.Count && tokens[at + 1].Text == ",")))
        {
            at++;
            return tokens[at - 1].Value;
        }

        return null;
    }

    // Whether the query goes on with this word after a table. One engine or the other takes each of the rest as an alias, and
    // LIMIT, WITH, WINDOW, USING and NATURAL too unless what follows makes them the clause.
    private static bool GoesOn(List<QueryToken> tokens, int at)
    {
        var after = at + 1 < tokens.Count ? tokens[at + 1] : null;
        return tokens[at].Text.ToUpperInvariant() switch
        {
            "LIMIT" => after is { Kind: QueryTokenKind.Number or QueryTokenKind.Parameter or QueryTokenKind.Operator } or { Text: "(" },
            "WITH" or "USING" => after?.Text == "(",
            "WINDOW" => after is not null && IsName(after) && at + 2 < tokens.Count && tokens[at + 2].Is("AS"),
            "NATURAL" => JoinFollows(tokens, at),
            var word => AfterTable.Contains(word),
        };
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName;

    /// <summary>One SELECT: its enclosing block, how deep its parentheses are, and what it reads and names.</summary>
    internal sealed class Block(Block? parent, int depth, string? cte, bool inFrom)
    {
        public Block? Parent { get; } = parent;

        public int Depth { get; } = depth;

        /// <summary>The CTE whose body it is in; null after the first SELECT outside them.</summary>
        public string? Cte { get; } = cte;

        /// <summary>The aliases written without AS: the word can be a clause's (customers TABLESAMPLE (…)), so none is sure.</summary>
        public HashSet<string> Unsure { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether it is a subquery in its parent's FROM, which doesn't see the tables beside it.</summary>
        public bool IsDerived { get; } = inFrom;

        /// <summary>Alias or table name to the things on its table; null for a CTE or a subquery.</summary>
        public Dictionary<string, OntologyQueryRule.TableThings?> Aliases { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<OntologyQueryRule.TableThings> Tables { get; } = [];

        /// <summary>
        /// Its tables under their own names, whatever alias was read: customers FOR JSON PATH and customers TABLESAMPLE (…)
        /// have none, though a word follows.
        /// </summary>
        public List<(string Name, OntologyQueryRule.TableThings Table)> Own { get; } = [];

        /// <summary>The names its tables and subqueries go by.</summary>
        public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The names AS gives its columns, as written: an engine can take one in another case for a column.</summary>
        public HashSet<string> Outputs { get; } = new(StringComparer.Ordinal);

        public bool InOrderBy { get; set; }

        public bool InFrom { get; set; }
    }

    /// <summary>A table a block reads, where its name stands and its alias.</summary>
    internal sealed record TableRead(List<string> Name, string? Alias, int At, Block Block);

    /// <summary>A column a block reads. <paramref name="Literal"/>: TRUE or FALSE, a value where no column has that name.</summary>
    internal sealed record ColumnRead(string? Qualifier, string Column, Block Block, bool OrderItem, bool Literal);

    /// <summary>What a query reads.</summary>
    internal sealed class Reading
    {
        public List<TableRead> Tables { get; } = [];

        /// <summary>Each CTE as it is written where it is defined, and where that is.</summary>
        public Dictionary<string, (string Name, int At)> Ctes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<int> Derived { get; } = [];

        public List<ColumnRead> Columns { get; } = [];

        public List<string> Refusals { get; } = [];

        /// <summary>How many tables and subqueries the query's FROMs name.</summary>
        public int Named { get; set; }

        /// <summary>A table read under a name that isn't plain.</summary>
        public string? Unplain { get; set; }
    }

    private sealed record Paren(string? Function, bool Derived, Block? Saved, bool Over);
}
