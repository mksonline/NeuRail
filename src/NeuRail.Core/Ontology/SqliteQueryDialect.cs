using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// QueryGuard's SQLite dialect (moved from M11's allow-list; no package, so it runs in the browser too). A hand
/// tokenizer reads comments, text, quoted names, numbers and parameters, so none of them can hide a statement or trip a
/// check; statements are split at <c>;</c> and classed by their first word (after <c>WITH</c>'s tables). Inside a read,
/// a word that writes, changes a setting or a transaction, runs code, reaches files or reads the catalog is refused,
/// also when it is glued to a literal (<c>'x'COMMIT</c>) or a number (<c>0xFSET</c>, <c>1COMMIT</c>), or called through a
/// quoted name (<c>"load_extension"(…)</c>).
/// </summary>
public sealed class SqliteQueryDialect : IQueryDialect
{
    /// <summary>The dialect's id, the database credential's engine.</summary>
    public const string DialectId = "sqlite";

    private static readonly Dictionary<string, QueryStatementKind> Starts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SELECT"] = QueryStatementKind.Read,
        ["VALUES"] = QueryStatementKind.Read,
        ["INSERT"] = QueryStatementKind.Write,
        ["UPDATE"] = QueryStatementKind.Write,
        ["DELETE"] = QueryStatementKind.Write,
        ["REPLACE"] = QueryStatementKind.Write,
        ["UPSERT"] = QueryStatementKind.Write,
        ["MERGE"] = QueryStatementKind.Write,
        ["CREATE"] = QueryStatementKind.Schema,
        ["DROP"] = QueryStatementKind.Schema,
        ["ALTER"] = QueryStatementKind.Schema,
        ["REINDEX"] = QueryStatementKind.Schema,
        ["VACUUM"] = QueryStatementKind.Schema,
        ["ANALYZE"] = QueryStatementKind.Schema,
        ["TRUNCATE"] = QueryStatementKind.Schema,
        ["BEGIN"] = QueryStatementKind.Transaction,
        ["COMMIT"] = QueryStatementKind.Transaction,
        ["END"] = QueryStatementKind.Transaction,
        ["ROLLBACK"] = QueryStatementKind.Transaction,
        ["SAVEPOINT"] = QueryStatementKind.Transaction,
        ["RELEASE"] = QueryStatementKind.Transaction,
        ["PRAGMA"] = QueryStatementKind.Setting,
        ["ATTACH"] = QueryStatementKind.Setting,
        ["DETACH"] = QueryStatementKind.Setting,
        ["SET"] = QueryStatementKind.Setting,
        ["USE"] = QueryStatementKind.Setting,
        ["DECLARE"] = QueryStatementKind.Setting,
        ["EXEC"] = QueryStatementKind.Code,
        ["EXECUTE"] = QueryStatementKind.Code,
        ["CALL"] = QueryStatementKind.Code,
    };

    // Words a read never needs, by the code they get.
    private static readonly HashSet<string> Writes = new(StringComparer.OrdinalIgnoreCase)
    {
        "INSERT", "UPDATE", "DELETE", "MERGE", "UPSERT", "RETURNING", "INTO", "DROP", "CREATE", "ALTER", "TRUNCATE", "RENAME",
        "GRANT", "REVOKE", "DENY", "VACUUM", "REINDEX", "ANALYZE", "BEGIN", "COMMIT", "ROLLBACK", "SAVEPOINT", "RELEASE",
        "ATTACH", "DETACH", "PRAGMA", "USE", "SET", "DECLARE", "NEXT",
    };

    private static readonly HashSet<string> Dynamic = new(StringComparer.OrdinalIgnoreCase) { "EXEC", "EXECUTE", "SP_EXECUTESQL" };

    private static readonly HashSet<string> Outside = new(StringComparer.OrdinalIgnoreCase)
    {
        "LOAD_EXTENSION", "READFILE", "WRITEFILE", "EDIT", "FTS3_TOKENIZER", "OPENROWSET", "OPENDATASOURCE", "OPENQUERY", "OPENXML",
        "BULK", "BACKUP", "RESTORE", "READTEXT", "WRITETEXT", "UPDATETEXT", "WAITFOR", "SHUTDOWN", "KILL", "DBCC", "RECONFIGURE", "CHECKPOINT",
    };

    private static readonly HashSet<string> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        "sqlite_master", "sqlite_schema", "sqlite_temp_master", "sqlite_temp_schema", "sqlite_sequence", "sqlite_stat1", "sqlite_stat2",
        "sqlite_stat3", "sqlite_stat4", "sqlite_dbpage", "dbstat",
    };

    /// <inheritdoc />
    public string Id => DialectId;

    /// <inheritdoc />
    public QueryAnalysis Analyze(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (tokens, problem) = Tokenize(query);
        if (problem is not null)
        {
            return new QueryAnalysis { Tokens = tokens, Statements = [], Issues = [problem] };
        }

        var statements = new List<QueryStatement>();
        var issues = new List<ValidationIssue>();
        foreach (var statement in Split(tokens))
        {
            var (kind, keyword) = Classify(statement);
            statements.Add(new QueryStatement(kind, keyword, statement[0].Start));
            if (kind == QueryStatementKind.Read)
            {
                issues.AddRange(Inside(statement));
            }
        }

        return new QueryAnalysis { Tokens = tokens, Statements = statements, Issues = [.. issues.DistinctBy(issue => issue.Message)] };
    }

    /// <summary>Reads a query into tokens, or the problem when a comment, literal or name isn't closed.</summary>
    internal static (List<QueryToken> Tokens, ValidationIssue? Problem) Tokenize(string query)
    {
        var tokens = new List<QueryToken>();
        var i = 0;
        while (i < query.Length)
        {
            var c = query[i];
            var start = i;
            if (c <= 0x7F && char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '-' && At(query, i + 1, '-'))
            {
                while (i < query.Length && query[i] is not ('\n' or '\r'))
                {
                    i++;
                }

                // SQLite reads on to the \n: a lone \r would show the check text the database takes as a comment.
                if (i < query.Length && query[i] == '\r' && !At(query, i + 1, '\n'))
                {
                    return (tokens, Unreadable("A -- comment ends with a lone carriage return, which databases read differently."));
                }

                tokens.Add(new QueryToken(QueryTokenKind.Comment, query[start..i], start, query[(start + 2)..i]));
            }
            else if (c == '/' && At(query, i + 1, '*'))
            {
                var close = query.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    return (tokens, Unreadable("A comment isn't closed: a /* has no */."));
                }

                i = close + 2;
                tokens.Add(new QueryToken(QueryTokenKind.Comment, query[start..i], start, query[(start + 2)..close]));
            }
            else if (c is '\'' or '"' or '`' or '[')
            {
                var close = c == '[' ? ']' : c;
                i++;
                while (true)
                {
                    if (i >= query.Length)
                    {
                        return (tokens, Unreadable(c == '\'' ? "A text in quotes isn't closed." : "A quoted name isn't closed."));
                    }

                    if (query[i] == close)
                    {
                        if (close != ']' && At(query, i + 1, close))
                        {
                            i += 2;
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                i++;
                var inner = query[(start + 1)..(i - 1)];
                // SQLite reads a quoted text next to a dot as a name ('customers'.'email'), so it is one here too: the
                // ontology check and the result labels then see the column it reads.
                var dotted = (tokens.FindLast(token => token.Kind != QueryTokenKind.Comment)?.Text == ".") || NextIsDot(query, i);
                tokens.Add(c == '\'' && !dotted
                    ? new QueryToken(QueryTokenKind.Text, query[start..i], start, inner.Replace("''", "'", StringComparison.Ordinal))
                    : new QueryToken(QueryTokenKind.QuotedName, query[start..i], start, close == ']' ? inner : inner.Replace(new string(close, 2), close.ToString(), StringComparison.Ordinal)));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < query.Length && char.IsAsciiDigit(query[i + 1])))
            {
                while (i < query.Length && (IsNameChar(query[i]) || query[i] is '.' || (query[i] is '+' or '-' && query[i - 1] is 'e' or 'E' && !query[start..i].StartsWith("0x", StringComparison.OrdinalIgnoreCase))))
                {
                    i++;
                }

                tokens.Add(new QueryToken(QueryTokenKind.Number, query[start..i], start, query[start..i]));
            }
            else if (c == '?')
            {
                // Digits only: ?1FROM is ?1 and then FROM.
                i++;
                while (i < query.Length && char.IsAsciiDigit(query[i]))
                {
                    i++;
                }

                tokens.Add(new QueryToken(QueryTokenKind.Parameter, query[start..i], start, query[start..i]));
            }
            else if (c is '@' or ':' or '$' or '#' && i + 1 < query.Length && IsNameChar(query[i + 1]))
            {
                i++;
                while (i < query.Length && IsNameChar(query[i]))
                {
                    i++;
                }

                tokens.Add(new QueryToken(QueryTokenKind.Parameter, query[start..i], start, query[start..i]));
            }
            else if (IsNameChar(c))
            {
                while (i < query.Length && IsNameChar(query[i]))
                {
                    i++;
                }

                tokens.Add(new QueryToken(QueryTokenKind.Word, query[start..i], start, query[start..i]));
            }
            else if (c is '(' or ')' or ',' or '.' or ';')
            {
                i++;
                tokens.Add(new QueryToken(QueryTokenKind.Punctuation, c.ToString(), start, c.ToString()));
            }
            else if (c > 0x7F)
            {
                return (tokens, ValidationIssue.Error(
                    IssueCodes.QueryUnreadable, $"The query has a space that isn't a plain one (U+{(int)c:X4}), which databases read as part of a name.", "Replace it with a plain space."));
            }
            else
            {
                var two = i + 1 < query.Length ? query.Substring(i, 2) : string.Empty;
                i += two is "<=" or ">=" or "<>" or "!=" or "==" or "||" or "<<" or ">>" or "->" ? 2 : 1;
                tokens.Add(new QueryToken(QueryTokenKind.Operator, query[start..i], start, query[start..i]));
            }
        }

        return (tokens, null);
    }

    // The statements, split at ; outside parentheses; comments left out, empty statements dropped.
    private static IEnumerable<List<QueryToken>> Split(List<QueryToken> tokens)
    {
        var current = new List<QueryToken>();
        foreach (var token in tokens.Where(token => token.Kind != QueryTokenKind.Comment))
        {
            if (token.Text == ";")
            {
                if (current.Count > 0)
                {
                    yield return current;
                }

                current = [];
            }
            else
            {
                current.Add(token);
            }
        }

        if (current.Count > 0)
        {
            yield return current;
        }
    }

    // A statement's kind from its first word; after WITH, from the first statement word outside the tables' parentheses.
    private static (QueryStatementKind Kind, string Keyword) Classify(List<QueryToken> statement)
    {
        var first = statement[0];
        if (first.Is("WITH"))
        {
            var depth = 0;
            foreach (var token in statement.Skip(1))
            {
                depth += token.Text == "(" ? 1 : token.Text == ")" ? -1 : 0;
                if (depth == 0 && token.Kind == QueryTokenKind.Word && Starts.TryGetValue(token.Text, out var kind))
                {
                    return (kind, token.Text.ToUpperInvariant());
                }
            }

            return (QueryStatementKind.Other, "WITH");
        }

        return first.Kind == QueryTokenKind.Word && Starts.TryGetValue(first.Text, out var started)
            ? (started, first.Text.ToUpperInvariant())
            : (QueryStatementKind.Other, first.Text.ToUpperInvariant());
    }

    // What a read may not use inside it.
    private static IEnumerable<ValidationIssue> Inside(List<QueryToken> statement)
    {
        for (var i = 0; i < statement.Count; i++)
        {
            var token = statement[i];
            var called = i + 1 < statement.Count && statement[i + 1].Text == "(";
            foreach (var word in Words(token, called))
            {
                if (Catalog.Contains(word) || (word.StartsWith("pragma_", StringComparison.OrdinalIgnoreCase) && called)
                    || (word.Equals("sys", StringComparison.OrdinalIgnoreCase) && i + 1 < statement.Count && statement[i + 1].Text == "."))
                {
                    yield return ValidationIssue.Error(IssueCodes.QuerySystemCatalog, $"The query reads the system catalog ({word}).", "Read your own tables; NeuRail describes the schema for you.");
                }
                else if (Dynamic.Contains(word))
                {
                    yield return ValidationIssue.Error(IssueCodes.QueryDynamic, $"{word.ToUpperInvariant()} runs another query, which a query here may not do.", "Write the query itself, as one SELECT.");
                }
                else if (Outside.Contains(word) || word.StartsWith("xp_", StringComparison.OrdinalIgnoreCase) || word.StartsWith("sp_", StringComparison.OrdinalIgnoreCase)
                    || word.StartsWith("fn_", StringComparison.OrdinalIgnoreCase))
                {
                    yield return ValidationIssue.Error(IssueCodes.QueryReachesOutside, $"The query uses {word.ToUpperInvariant()}, which reaches outside the database.", "Read only tables of this database.");
                }
                else if (Writes.Contains(word) && !(called && word.Equals("REPLACE", StringComparison.OrdinalIgnoreCase)))
                {
                    yield return ValidationIssue.Error(IssueCodes.QueryNotARead, $"A read can't use {word.ToUpperInvariant()}.", "Write a plain SELECT; put a name that is also a SQL word in double quotes.");
                }
            }
        }
    }

    // The words a token is checked as: a word; a quoted name that is called or names the catalog; and a number or $-parameter
    // read from each of its letters, as SQL Server reads 1COMMIT or 0xFSET as a number and then a keyword.
    private static IEnumerable<string> Words(QueryToken token, bool called)
    {
        switch (token.Kind)
        {
            case QueryTokenKind.Word:
                yield return token.Text;
                break;
            case QueryTokenKind.QuotedName when called || Catalog.Contains(token.Value):
                yield return token.Value;
                break;

            // SQLite reads 'name' as a name where a table belongs (FROM 'sqlite_master'), so text naming the catalog counts.
            case QueryTokenKind.Text when Catalog.Contains(token.Value):
                yield return token.Value;
                break;
            case QueryTokenKind.Number or QueryTokenKind.Parameter when token.Kind == QueryTokenKind.Number || token.Text.StartsWith('$'):
                for (var j = 1; j < token.Text.Length; j++)
                {
                    if (char.IsLetter(token.Text[j]))
                    {
                        yield return token.Text[j..];
                    }
                }

                break;
        }
    }

    // SQLite takes every character beyond ASCII as part of a name, a symbol or a mark too. The spaces among them, and the
    // byte order mark, which it skips in some places, are refused instead: nobody sees them.
    private static bool IsNameChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '_' or '$' || (c > 0x7F && !char.IsWhiteSpace(c) && c != '\uFEFF');

    private static bool At(string text, int index, char c) => index < text.Length && text[index] == c;

    // Whether the next character that isn't white space or in a comment is a dot.
    private static bool NextIsDot(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            else if (text[index] == '-' && At(text, index + 1, '-'))
            {
                index = text.IndexOf('\n', index) is >= 0 and var line ? line : text.Length;
            }
            else if (text[index] == '/' && At(text, index + 1, '*'))
            {
                index = text.IndexOf("*/", index + 2, StringComparison.Ordinal) is >= 0 and var close ? close + 2 : text.Length;
            }
            else
            {
                break;
            }
        }

        return At(text, index, '.');
    }

    private static ValidationIssue Unreadable(string message) =>
        ValidationIssue.Error(IssueCodes.QueryUnreadable, message, "Close it, then run again.");
}
