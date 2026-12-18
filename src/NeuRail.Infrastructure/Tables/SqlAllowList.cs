using System.Text;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Decides whether a statement may reach a database. Every read of <see cref="DataTableSource"/> goes through one rule,
/// so the Ontology's QueryGuard (M11.2) can replace it at that single choke point.
/// </summary>
public interface ISqlRule
{
    /// <summary>Checks a statement.</summary>
    /// <param name="sql">The statement as written.</param>
    /// <returns>Why it is refused, written for the user; <see langword="null"/> when it may run.</returns>
    string? Refuse(string sql);
}

/// <summary>
/// The Data Table SQL rule (R2.10): an allow-list check, not a full parser. Comments, text literals and quoted names are
/// masked first, so they can neither hide a second statement nor trip the check. Then the statement must be one
/// statement that starts with <c>SELECT</c> or <c>WITH</c>, and no word that writes, changes the schema, reaches files
/// or other servers, or runs code may appear in it. A read-only connection stays the second wall.
/// </summary>
internal sealed class SqlAllowList : ISqlRule
{
    // Whole words (outside comments, literals and quoted names) that a read never needs.
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        // Writes and schema changes.
        "INSERT", "UPDATE", "DELETE", "MERGE", "UPSERT", "RETURNING", "INTO", "DROP", "CREATE", "ALTER", "TRUNCATE", "RENAME",
        "GRANT", "REVOKE", "DENY", "VACUUM", "REINDEX", "ANALYZE",
        // Other databases, settings and files.
        "ATTACH", "DETACH", "PRAGMA", "USE", "BACKUP", "RESTORE", "BULK", "OPENROWSET", "OPENDATASOURCE", "OPENQUERY", "OPENXML",
        "READTEXT", "WRITETEXT", "UPDATETEXT",
        // Running code, waiting and server control.
        "EXEC", "EXECUTE", "DECLARE", "SET", "WAITFOR", "SHUTDOWN", "KILL", "DBCC", "RECONFIGURE", "CHECKPOINT",
        // Transactions, which the source controls.
        "BEGIN", "COMMIT", "ROLLBACK", "SAVEPOINT", "RELEASE",
        // SQLite functions that load code or touch files.
        "LOAD_EXTENSION", "READFILE", "WRITEFILE", "EDIT", "FTS3_TOKENIZER",
        // A sequence's next value changes it.
        "NEXT",
    };

    /// <inheritdoc />
    public string? Refuse(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        if (string.IsNullOrWhiteSpace(sql))
        {
            return "The statement is empty. Write a SELECT, or give a table name instead.";
        }

        if (sql.Length > DataTableQuery.MaxSqlLength)
        {
            return $"Keep the statement to {DataTableQuery.MaxSqlLength} characters.";
        }

        if (Mask(sql) is not { } masked)
        {
            return "A comment, text or quoted name in the statement isn't closed, or a comment holds another /*. Fix it, then run again.";
        }

        var body = masked.TrimEnd();
        if (body.EndsWith(';'))
        {
            body = body[..^1];
        }

        if (body.Contains(';', StringComparison.Ordinal))
        {
            return "Write one statement only: a ; may only end it.";
        }

        var words = Words(body).ToList();
        if (words.Count == 0 || !(words[0].Equals("SELECT", StringComparison.OrdinalIgnoreCase) || words[0].Equals("WITH", StringComparison.OrdinalIgnoreCase)))
        {
            return "Data Table only reads: the statement must start with SELECT or WITH.";
        }

        var refused = words.FirstOrDefault(word => Refused.Contains(word) || word.StartsWith("xp_", StringComparison.OrdinalIgnoreCase) || word.StartsWith("sp_", StringComparison.OrdinalIgnoreCase) || word.StartsWith("fn_", StringComparison.OrdinalIgnoreCase));
        return refused is null
            ? null
            : $"Data Table only reads, so a statement can't use {refused.ToUpperInvariant()}. Write a plain SELECT; put a name that is also a SQL word in double quotes.";
    }

    /// <summary>
    /// The statement with comments as spaces and literals and quoted names as <c> _ </c>, spaced so a word written
    /// straight after one (<c>'x'COMMIT</c>) stays a word; a quoted name that is called (<c>"load_extension"(…)</c>) is
    /// kept, unquoted, so the word check sees it. <see langword="null"/> when a comment, literal or name isn't closed.
    /// </summary>
    internal static string? Mask(string sql)
    {
        var masked = new StringBuilder(sql.Length);
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c == '-' && At(sql, i + 1, '-'))
            {
                while (i < sql.Length && sql[i] is not ('\n' or '\r'))
                {
                    i++;
                }

                masked.Append(' ');
            }
            else if (c == '/' && At(sql, i + 1, '*'))
            {
                // SQL Server nests block comments and SQLite doesn't, so a /* inside a comment would be read differently
                // by the two: refuse it rather than guess.
                var close = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0 || sql.IndexOf("/*", i + 2, close - i - 2, StringComparison.Ordinal) >= 0)
                {
                    return null;
                }

                i = close + 2;
                masked.Append(' ');
            }
            else if (c is '\'' or '"' or '`' or '[')
            {
                var close = c == '[' ? ']' : c;
                var start = ++i;
                while (true)
                {
                    if (i >= sql.Length)
                    {
                        return null;
                    }

                    if (sql[i] == close)
                    {
                        if (At(sql, i + 1, close))
                        {
                            i += 2; // a doubled quote is part of the literal
                            continue;
                        }

                        break;
                    }

                    i++;
                }

                var content = sql[start..i];
                i++;
                var called = c != '\'' && NextIsParenthesis(sql, i) && content.Length > 0 && content.All(ch => char.IsLetterOrDigit(ch) || ch == '_');
                masked.Append(' ').Append(called ? content : "_").Append(' ');
            }
            else
            {
                masked.Append(c);
                i++;
            }
        }

        return masked.ToString();
    }

    private static bool At(string text, int index, char c) => index < text.Length && text[index] == c;

    private static bool NextIsParenthesis(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return At(text, index, '(');
    }

    private static IEnumerable<string> Words(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var part = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '$' or '@' or '#');
            if (part && start < 0)
            {
                start = i;
            }
            else if (!part && start >= 0)
            {
                var word = text[start..i];
                yield return word;
                if (char.IsDigit(word[0]) || word[0] == '$')
                {
                    // SQL Server reads 1COMMIT, 0xFSET or $1EXEC as a number and then a keyword: a word that starts as a
                    // number is checked from each of its letters too.
                    for (var j = 1; j < word.Length; j++)
                    {
                        if (char.IsLetter(word[j]))
                        {
                            yield return word[j..];
                        }
                    }
                }

                start = -1;
            }
        }
    }
}
