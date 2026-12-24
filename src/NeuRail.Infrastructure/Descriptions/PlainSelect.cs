using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// A <c>SELECT</c> simple enough to say which result column is which column of which table: one <c>SELECT</c>, tables
/// named with at most their schema, joined plainly. Everything else isn't one, whatever it does: what isn't understood
/// to its end is refused, since a table nobody saw may be where a column comes from.
/// </summary>
/// <param name="Tables">The tables, as written.</param>
/// <param name="Columns">Each item's column; <see langword="null"/> for an item that isn't a column as it is.</param>
/// <param name="IsStar">Whether it selects <c>*</c> of its tables and nothing else.</param>
internal sealed record PlainSelect(IReadOnlyList<string> Tables, IReadOnlyList<SelectedColumn?> Columns, bool IsStar)
{
    // Words after which a value may have another source, or another column's name. USING and NATURAL give the column of
    // one table for that of another.
    private static readonly HashSet<string> Refused = new(StringComparer.OrdinalIgnoreCase)
    {
        "WITH", "FOR", "APPLY", "PIVOT", "UNPIVOT", "UNION", "INTERSECT", "EXCEPT", "INTO", "VALUES", "USING", "NATURAL",
    };

    private static readonly HashSet<string> Joins = new(StringComparer.OrdinalIgnoreCase) { "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS" };

    private static readonly HashSet<string> Clauses = new(StringComparer.OrdinalIgnoreCase) { "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT", "OPTION" };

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
        if (items is null || end >= read.Count || !read[end].Is("FROM") || TablesOf(read, end + 1) is not { } tables)
        {
            return null;
        }

        IReadOnlyList<string> names = [.. tables.Select(table => table.Written)];
        return items is [[.., { Text: "*" }] only] && (only.Count == 1 || (only.Count == 3 && only[1].Text == "." && TableOf([only[0]], tables) is not null))
            ? new PlainSelect(names, [], IsStar: true)
            : new PlainSelect(names, items.ConvertAll(item => ColumnOf(item, tables)), IsStar: false);
    }

    // name, table.name or schema.table.name, with or without AS another. The table must be one the query names, and only
    // one: on SQL Server, location.lat is a part of a column.
    private static SelectedColumn? ColumnOf(List<QueryToken> item, List<FromTable> tables)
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

        if (parts.Count is 0 or > 3 || item[at - 1].Text == ".")
        {
            return null;
        }

        var table = parts.Count == 1 ? null : TableOf(parts[..^1], tables);
        at += at < item.Count && item[at].Is("AS") ? 1 : 0;
        var isPlain = at == item.Count || (at == item.Count - 1 && (IsName(item[at]) || item[at].Kind == QueryTokenKind.Text));
        return isPlain && (parts.Count == 1 || table is not null) ? new SelectedColumn(parts[^1].Value, table) : null;
    }

    // Which table a column's qualifier means, by its place: a table with another name in the query goes only by that.
    private static int? TableOf(List<QueryToken> qualifier, List<FromTable> tables)
    {
        var name = OntologyTableKey.Fold(qualifier[^1].Value);
        var found = tables.Select((table, i) => (table, i)).Where(each => IsName(qualifier[^1]) && each.table.Label == name
            && (qualifier.Count == 1 || (!each.table.IsRenamed && each.table.Schema == OntologyTableKey.Fold(qualifier[0].Value)))).ToList();
        return found is [var only] ? only.i : null;
    }

    // The tables of a FROM; null when anything in it is more than a name or a join.
    private static List<FromTable>? TablesOf(List<QueryToken> read, int at)
    {
        var tables = new List<FromTable>();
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

            // Another database, or a name whose own dots would be taken for its schema's, or that is another without its spaces.
            if (parts.Count > 2 || parts.Exists(part => part.Contains('.', StringComparison.Ordinal) || part.Trim() != part))
            {
                return null;
            }

            var isNamed = at < read.Count && read[at].Is("AS");
            at += isNamed ? 1 : 0;
            var isRenamed = at < read.Count && IsTableName(read[at]);
            if (isNamed && !isRenamed)
            {
                return null;
            }

            tables.Add(new FromTable(
                string.Join('.', parts), parts.Count > 1 ? OntologyTableKey.Fold(parts[0]) : null, OntologyTableKey.Fold(isRenamed ? read[at].Value : parts[^1]), isRenamed));
            at = AfterCondition(read, at + (isRenamed ? 1 : 0));
            if (at >= read.Count || read[at].Text == ";" || StartsClause(read, at))
            {
                // A join after a clause: what looked like the clause was a name.
                return read.Skip(at).Any(token => token.Is("JOIN")) ? null : tables;
            }

            if (read[at].Text != ",")
            {
                while (at < read.Count && IsWord(read, at, Joins) && !read[at].Is("JOIN"))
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

    // Past ON …: a condition only compares.
    private static int AfterCondition(List<QueryToken> read, int at)
    {
        if (at >= read.Count || !read[at].Is("ON"))
        {
            return at;
        }

        var level = 0;
        for (at++; at < read.Count; at++)
        {
            var isCall = at + 1 < read.Count && read[at + 1].Text == "(";
            if (level == 0 && (read[at].Text is "," or ";" || StartsClause(read, at) || (IsWord(read, at, Joins) && !isCall)))
            {
                break;
            }

            level += read[at].Text == "(" ? 1 : read[at].Text == ")" ? -1 : 0;
        }

        return at;
    }

    // LIMIT is a name like any other on SQL Server, and OPTION on SQLite: only what follows says that it is the clause.
    private static bool StartsClause(List<QueryToken> read, int at)
    {
        if (!IsWord(read, at, Clauses))
        {
            return false;
        }

        var next = at + 1 < read.Count ? read[at + 1] : null;
        return read[at].Value.ToUpperInvariant() switch
        {
            "GROUP" or "ORDER" => next?.Is("BY") == true,
            "LIMIT" => next?.Kind is QueryTokenKind.Number or QueryTokenKind.Parameter,
            "OPTION" => next?.Text == "(",
            _ => true,
        };
    }

    private static bool IsName(QueryToken token) => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName;

    private static bool IsTableName(QueryToken token) =>
        token.Kind == QueryTokenKind.QuotedName || (token.Kind == QueryTokenKind.Word && !Joins.Contains(token.Value) && !Clauses.Contains(token.Value) && !token.Is("ON") && !token.Is("AS"));

    // Not a column or a table of that name: s.limit, left.id.
    private static bool IsWord(List<QueryToken> read, int at, HashSet<string> words) =>
        read[at].Kind == QueryTokenKind.Word && words.Contains(read[at].Value) && (at == 0 || read[at - 1].Text != ".") && (at + 1 >= read.Count || read[at + 1].Text != ".");

    private sealed record FromTable(string Written, string? Schema, string Label, bool IsRenamed);
}

/// <summary>A result column that is a column as it is.</summary>
/// <param name="Name">The column's name.</param>
/// <param name="Table">The place of its table among the query's; <see langword="null"/> when the query doesn't say.</param>
internal sealed record SelectedColumn(string Name, int? Table);
