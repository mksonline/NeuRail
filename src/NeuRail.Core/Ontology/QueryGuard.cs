using System.Globalization;
using System.Text.RegularExpressions;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Checks a query before it reaches a database (R2.24, spec §5.5a, DEC-075): an allow-list by statement kind, not a
/// list of bad words. Errors (FCH7401–FCH7499) refuse anything but one read: writes and schema changes, queries that
/// build queries, more than one statement, comments that hide code, system catalogs, reaching files or servers, and
/// values written where parameters are required. Warnings (FCH7501–FCH7599) point at likely mistakes. The dialect reads
/// the query; the same check runs in Check, before a run and in the read itself. A read-only connection stays the
/// second wall.
/// </summary>
public static partial class QueryGuard
{
    /// <summary>The longest query, in characters.</summary>
    public const int MaxLength = DataTableQuery.MaxSqlLength;

    private const string ReadOnly = "Write one statement that only reads: a SELECT, or WITH … SELECT.";

    // Words that make a comment code rather than a note.
    private static readonly HashSet<string> CodeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "DROP", "CREATE", "ALTER", "TRUNCATE", "EXEC", "EXECUTE", "UNION",
        "DECLARE", "GRANT", "REVOKE", "ATTACH", "PRAGMA", "WAITFOR", "SHUTDOWN",
    };

    private static readonly HashSet<string> Comparisons = new(StringComparer.Ordinal) { "=", "==", "<>", "!=", "<", "<=", ">", ">=" };

    private static readonly HashSet<string> ClauseEnds = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "GROUP", "ORDER", "HAVING", "LIMIT", "UNION", "EXCEPT", "INTERSECT", "WINDOW", "OFFSET", "FETCH", "FOR", "OPTION",
    };

    /// <summary>Checks a query.</summary>
    /// <param name="query">The query, with parameters in place of fills (<see cref="QueryTemplate.Parameterize"/>).</param>
    /// <param name="dialect">The query's language.</param>
    /// <param name="options">What the caller adds or relaxes; the defaults when <see langword="null"/>.</param>
    /// <returns>The errors and warnings; the query may run when none is an error.</returns>
    public static IReadOnlyList<ValidationIssue> Check(string query, IQueryDialect dialect, QueryGuardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(dialect);
        options ??= QueryGuardOptions.Default;
        if (string.IsNullOrWhiteSpace(query))
        {
            return [ValidationIssue.Error(IssueCodes.QueryEmptyOrTooLong, "The query is empty.", ReadOnly)];
        }

        if (query.Length > MaxLength)
        {
            return [ValidationIssue.Error(IssueCodes.QueryEmptyOrTooLong, $"The query has {query.Length:N0} characters; keep it to {MaxLength:N0}.", "Shorten the query.")];
        }

        var analysis = dialect.Analyze(query);
        var issues = new List<ValidationIssue>(analysis.Issues);
        if (issues.Any(issue => issue.Code == IssueCodes.QueryUnreadable))
        {
            return issues;
        }

        issues.AddRange(Statements(analysis.Statements));
        issues.AddRange(Comments(analysis.Tokens));
        if (options.RequireParameters)
        {
            issues.AddRange(analysis.Tokens.Where(token => token.Kind == QueryTokenKind.Text).Take(1).Select(token => ValidationIssue.Error(
                IssueCodes.QueryLiteralValue,
                $"The value {Short(token.Text)} is written into the query, which must take its values as parameters.",
                "Use a parameter, such as @p1, and give its value apart from the query.")));
        }

        if (issues.Count == 0)
        {
            issues.AddRange(Warnings(analysis.Tokens, options));
            foreach (var rule in options.Rules)
            {
                issues.AddRange(rule.Check(analysis));
            }
        }

        return issues;
    }

    private static IEnumerable<ValidationIssue> Statements(IReadOnlyList<QueryStatement> statements)
    {
        if (statements.Count == 0)
        {
            yield return ValidationIssue.Error(IssueCodes.QueryEmptyOrTooLong, "The query holds no statement, only comments.", ReadOnly);
            yield break;
        }

        if (statements.Count > 1)
        {
            yield return ValidationIssue.Error(
                IssueCodes.QueryManyStatements,
                $"The query holds {statements.Count} statements; only one may run.",
                "Keep one statement: a ; may only end it.");
        }

        foreach (var statement in statements.Where(statement => statement.Kind != QueryStatementKind.Read).DistinctBy(statement => statement.Keyword))
        {
            yield return statement.Kind == QueryStatementKind.Code
                ? ValidationIssue.Error(IssueCodes.QueryDynamic, $"{statement.Keyword} runs another query or code, which a query here may not do.", ReadOnly)
                : ValidationIssue.Error(IssueCodes.QueryNotARead, $"{statement.Keyword} {What(statement.Kind)}; a query here only reads.", ReadOnly);
        }
    }

    private static string What(QueryStatementKind kind) => kind switch
    {
        QueryStatementKind.Write => "changes rows",
        QueryStatementKind.Schema => "changes the schema",
        QueryStatementKind.Transaction => "controls a transaction",
        QueryStatementKind.Setting => "changes a setting or the connection",
        _ => "isn't a read",
    };

    // A comment that holds a statement word, an operator, a ; or another comment mark, or a hint (/*! or /*+), could make
    // a reader see one query and the database run another, or hide a filter that was meant to apply.
    private static IEnumerable<ValidationIssue> Comments(IReadOnlyList<QueryToken> tokens)
    {
        var hiding = tokens.FirstOrDefault(token => token.Kind == QueryTokenKind.Comment && HidesCode(token));
        if (hiding is not null)
        {
            yield return ValidationIssue.Error(
                IssueCodes.QueryHiddenComment,
                $"The comment {Short(hiding.Text)} holds code, which could hide what really runs.",
                "Delete the comment, or keep only words in it.");
        }
    }

    private static bool HidesCode(QueryToken comment)
    {
        var text = comment.Value;
        return text.TrimStart().StartsWith('!') || text.TrimStart().StartsWith('+')
            || text.Contains("/*", StringComparison.Ordinal) || text.Contains("*/", StringComparison.Ordinal)
            || text.IndexOfAny([';', '=', '<', '>']) >= 0
            || Word().Matches(text).Any(match => CodeWords.Contains(match.Value));
    }

    private static IEnumerable<ValidationIssue> Warnings(IReadOnlyList<QueryToken> all, QueryGuardOptions options)
    {
        var tokens = all.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        if (!options.RowsCapped && !tokens.Any(token => token.Is("LIMIT") || token.Is("TOP") || token.Is("FETCH")))
        {
            yield return ValidationIssue.Warning(IssueCodes.QueryNoRowLimit, "The query has no row limit.", "Add LIMIT (SQLite) or TOP (SQL Server), so a large table can't flood the run.");
        }

        for (var i = 1; i < tokens.Count; i++)
        {
            var before = tokens[i - 1];
            if (tokens[i].Text == "*" && (before.Is("SELECT") || before.Is("DISTINCT") || before.Is("ALL") || before.Text is "," or "."))
            {
                yield return ValidationIssue.Warning(IssueCodes.QuerySelectStar, "SELECT * reads every column, also ones added later.", "Name the columns you need.");
                break;
            }
        }

        var filtered = tokens.Any(token => token.Is("WHERE") || token.Is("HAVING") || token.Is("LIMIT") || token.Is("TOP") || token.Is("FETCH"));
        if (tokens.Any(token => token.Is("JOIN")) && !filtered)
        {
            yield return ValidationIssue.Warning(IssueCodes.QueryJoinWithoutFilter, "The query joins tables with no filter, which can multiply the rows.", "Add a WHERE, or a row limit.");
        }

        if (CrossProduct(tokens))
        {
            yield return ValidationIssue.Warning(
                IssueCodes.QueryCrossProduct,
                "The query pairs every row of one table with every row of another (a cross product).",
                "Join on a column both tables share, as in JOIN b ON b.id = a.b_id.");
        }

        if (NumberAsText(tokens) is { } text)
        {
            yield return ValidationIssue.Warning(IssueCodes.QueryNumberAsText, $"{Short(text.Text)} is a number written as text, compared with a value.", "Write the number without quotes.");
        }

        if (OpenDateRange(tokens) is { } column)
        {
            yield return ValidationIssue.Warning(
                IssueCodes.QueryOpenDateRange,
                $"The date filter on {column} has only one bound.",
                "Give both bounds, as in day >= '2026-03-01' AND day < '2026-04-01', or use BETWEEN.");
        }
    }

    private static bool CrossProduct(List<QueryToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Is("CROSS") && i + 1 < tokens.Count && tokens[i + 1].Is("JOIN"))
            {
                return true;
            }

            if (tokens[i].Is("ON") && i + 3 < tokens.Count && tokens[i + 1].Kind == QueryTokenKind.Number && tokens[i + 2].Text == "=" && tokens[i + 3].Text == tokens[i + 1].Text)
            {
                return true;
            }

            if (tokens[i].Is("FROM") && CommaJoinWithoutWhere(tokens, i))
            {
                return true;
            }
        }

        return false;
    }

    // FROM a, b at one depth, with no WHERE after it at that depth.
    private static bool CommaJoinWithoutWhere(List<QueryToken> tokens, int from)
    {
        var depth = 0;
        var comma = false;
        for (var i = from + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Text == "(")
            {
                depth++;
            }
            else if (token.Text == ")")
            {
                if (--depth < 0)
                {
                    break;
                }
            }
            else if (depth == 0 && token.Text == ",")
            {
                comma = true;
            }
            else if (depth == 0 && (token.Text == ";" || (token.Kind == QueryTokenKind.Word && ClauseEnds.Contains(token.Text))))
            {
                return comma && !token.Is("WHERE");
            }
        }

        return comma;
    }

    private static QueryToken? NumberAsText(List<QueryToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == QueryTokenKind.Text
                && decimal.TryParse(tokens[i].Value.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)
                && ((i > 0 && Comparisons.Contains(tokens[i - 1].Text)) || (i + 1 < tokens.Count && Comparisons.Contains(tokens[i + 1].Text))))
            {
                return tokens[i];
            }
        }

        return null;
    }

    // A column compared with a date literal by <, <=, > or >= on one side only (BETWEEN gives both).
    private static string? OpenDateRange(List<QueryToken> tokens)
    {
        var bounds = new Dictionary<string, (bool Lower, bool Upper)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i + 1 < tokens.Count; i++)
        {
            var op = tokens[i].Text;
            if (tokens[i].Is("BETWEEN") && IsName(tokens[i - 1]))
            {
                bounds[tokens[i - 1].Value] = (true, true);
                continue;
            }

            if (op is not ("<" or "<=" or ">" or ">="))
            {
                continue;
            }

            var (name, lower) = (tokens[i - 1], tokens[i + 1]) switch
            {
                var (left, right) when IsName(left) && IsDate(right) => (left.Value, op[0] == '>'),
                var (left, right) when IsDate(left) && IsName(right) => (right.Value, op[0] == '<'),
                _ => (null, false),
            };
            if (name is not null)
            {
                var seen = bounds.GetValueOrDefault(name);
                bounds[name] = lower ? seen with { Lower = true } : seen with { Upper = true };
            }
        }

        return bounds.FirstOrDefault(pair => pair.Value.Lower != pair.Value.Upper).Key;
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName;

    private static bool IsDate(QueryToken token) => token.Kind == QueryTokenKind.Text && DateLiteral().IsMatch(token.Value.Trim());

    private static string Short(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 40 ? line[..40] + "…" : line;
    }

    [GeneratedRegex(@"[A-Za-z_]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([ T]\d{2}:\d{2}(:\d{2}(\.\d+)?)?)?Z?$", RegexOptions.CultureInvariant)]
    private static partial Regex DateLiteral();
}

/// <summary>What a caller of <see cref="QueryGuard"/> adds or relaxes.</summary>
public sealed record QueryGuardOptions
{
    /// <summary>The defaults: values may be written in the query, and a missing row limit is warned about.</summary>
    public static QueryGuardOptions Default { get; } = new();

    /// <summary>Whether the reader caps the rows itself, as Data Table's row cap does, so a missing row limit isn't warned about (FCH7501).</summary>
    public bool RowsCapped { get; init; }

    /// <summary>Whether every value must be a parameter (FCH7405), as for a query a model wrote.</summary>
    public bool RequireParameters { get; init; }

    /// <summary>Extra checks run when the query passes the guard's own, such as the ontology check.</summary>
    public IReadOnlyList<IQueryGuardRule> Rules { get; init; } = [];
}
