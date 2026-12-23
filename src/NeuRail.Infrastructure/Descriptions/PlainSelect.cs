using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// A <c>SELECT</c> simple enough to say which result column is which column of which table: one <c>SELECT</c>, tables
/// named with at most their schema, joined plainly. Everything else isn't one, whatever it does.
/// </summary>
/// <param name="Tables">The tables, as written.</param>
/// <param name="Columns">Each item's column; <see langword="null"/> for an item that isn't a column as it is.</param>
/// <param name="IsStar">Whether it selects <c>*</c> and nothing else.</param>
internal sealed record PlainSelect(IReadOnlyList<string> Tables, IReadOnlyList<string?> Columns, bool IsStar)
{
    // Words after which a value may have another source, or another column's name.
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "WITH", "FOR", "APPLY", "PIVOT", "UNPIVOT", "UNION", "INTERSECT", "EXCEPT", "INTO", "VALUES",
    };

    private static readonly HashSet<string> Joins = new(StringComparer.OrdinalIgnoreCase) { "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL" };

    private static readonly HashSet<string> Clauses = new(StringComparer.OrdinalIgnoreCase) { "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT", "OFFSET", "WINDOW", "OPTION" };

    /// <summary>Takes a query apart.</summary>
    /// <param name="tokens">Its tokens, from its dialect.</param>
    /// <returns>The parts; <see langword="null"/> when it isn't plain.</returns>
    public static PlainSelect? Of(IReadOnlyList<QueryToken> tokens)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        if (read.Count == 0 || !read[0].Is("SELECT") || read.Exists(token => token.Kind == QueryTokenKind.Word && Refused.Contains(token.Value)))
        {
            return null;
        }

        var (items, end) = ResultLabels.SelectList(read);
        if (items is null || end >= read.Count || !read[end].Is("FROM") || TablesOf(read, end + 1) is not { } from)
        {
            return null;
        }

        return items is [[.., { Text: "*" }] only] && (only.Count == 1 || (only.Count == 3 && Qualifies(only, 0, from.Known) && only[1].Text == "."))
            ? new PlainSelect(from.Tables, [], IsStar: true)
            : new PlainSelect(from.Tables, items.ConvertAll(item => ColumnOf(item, from.Known)), IsStar: false);
    }

    // name, table.name or schema.table.name, with or without AS another. The table must be one the query names: on
    // SQL Server, location.lat is a part of a column.
    private static string? ColumnOf(List<QueryToken> item, HashSet<string> known)
    {
        var parts = new List<QueryToken>();
        var at = 0;
        while (at < item.Count && IsName(item[at]))
        {
            parts.Add(item[at++]);
            if (at >= item.Count || item[at].Text != ".")
            {
                break;
            }

            at++;
        }

        if (parts.Count is 0 or > 3 || item[at - 1].Text == "." || (parts.Count > 1 && !Qualifies(parts, parts.Count - 2, known)))
        {
            return null;
        }

        at += at < item.Count && item[at].Is("AS") ? 1 : 0;
        return at == item.Count || (at == item.Count - 1 && (IsName(item[at]) || item[at].Kind == QueryTokenKind.Text)) ? parts[^1].Value : null;
    }

    private static bool Qualifies(List<QueryToken> tokens, int at, HashSet<string> known) => IsName(tokens[at]) && known.Contains(OntologyTableKey.Fold(tokens[at].Value));

    // The tables of a FROM and what the query calls them; null when anything in it is more than a name or a join.
    private static (IReadOnlyList<string> Tables, HashSet<string> Known)? TablesOf(List<QueryToken> read, int at)
    {
        var tables = new List<string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (at >= read.Count || !IsTableName(read[at]))
            {
                return null;
            }

            var parts = new List<string> { read[at++].Value };
            while (at + 1 < read.Count && read[at].Text == "." && IsName(read[at + 1]))
            {
                parts.Add(read[at + 1].Value);
                at += 2;
            }

            // Another database, or a name whose own dots would be taken for its schema's.
            if (parts.Count > 2 || parts.Exists(part => part.Contains('.', StringComparison.Ordinal)))
            {
                return null;
            }

            tables.Add(string.Join('.', parts));
            known.Add(OntologyTableKey.Fold(parts[^1]));
            var isNamed = at < read.Count && read[at].Is("AS");
            at += isNamed ? 1 : 0;
            if (at < read.Count && IsTableName(read[at]))
            {
                known.Add(OntologyTableKey.Fold(read[at++].Value));
            }
            else if (isNamed)
            {
                return null;
            }

            at = AfterCondition(read, at);
            if (at >= read.Count || read[at].Text == ";" || IsWord(read[at], Clauses))
            {
                return (tables, known);
            }

            if (read[at].Text != ",")
            {
                while (at < read.Count && IsWord(read[at], Joins) && !read[at].Is("JOIN"))
                {
                    at++;
                }

                if (at >= read.Count || !read[at].Is("JOIN"))
                {
                    return null;
                }
            }

            at++;
        }
    }

    // Past ON … or USING (…): a condition only compares.
    private static int AfterCondition(List<QueryToken> read, int at)
    {
        if (at >= read.Count || !(read[at].Is("ON") || read[at].Is("USING")))
        {
            return at;
        }

        var level = 0;
        for (at++; at < read.Count; at++)
        {
            var isCall = at + 1 < read.Count && read[at + 1].Text == "(";
            if (level == 0 && (read[at].Text is "," or ";" || IsWord(read[at], Clauses) || (IsWord(read[at], Joins) && !isCall)))
            {
                break;
            }

            level += read[at].Text == "(" ? 1 : read[at].Text == ")" ? -1 : 0;
        }

        return at;
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName;

    private static bool IsTableName(QueryToken token) =>
        token.Kind == QueryTokenKind.QuotedName || (token.Kind == QueryTokenKind.Word && !Joins.Contains(token.Value) && !Clauses.Contains(token.Value) && !token.Is("ON") && !token.Is("USING") && !token.Is("AS"));

    private static bool IsWord(QueryToken token, HashSet<string> words) => token.Kind == QueryTokenKind.Word && words.Contains(token.Value);
}
