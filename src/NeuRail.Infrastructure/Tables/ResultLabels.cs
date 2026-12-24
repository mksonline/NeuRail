using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Labels a written query's result columns by where their values come from, not by their names (redaction at the
/// source, DEC-079): <c>SELECT email AS name</c> must not take <c>name</c>'s label. A value can only come from a column
/// the query names, so when it names no Confidential column nothing changes. Otherwise, in a single plain
/// <c>SELECT</c>, each result column whose expression names a Confidential column is Confidential; with more than one
/// <c>SELECT</c> (a CTE, a subquery, a <c>UNION</c>) or a select list that can't be matched to the result, every column
/// is (fail closed). <c>*</c> names every column: what it gives is told by its name, or is Confidential when the names
/// can't be trusted. A Confidential column that <c>FROM</c> hands on under another name, such as
/// <c>json_each(p.email)</c>, makes every column Confidential too. With no ontology a plain <c>COUNT(…)</c> of a Confidential column shows.
/// </summary>
internal static class ResultLabels
{
    /// <summary>The table with the result columns that may hold Confidential values labelled Confidential.</summary>
    /// <param name="table">The result.</param>
    /// <param name="tokens">The query's tokens, from its dialect.</param>
    /// <param name="confidential">The Confidential columns of the things the query may read.</param>
    /// <param name="showCounts">Whether a result column that is only a <c>COUNT(…)</c> keeps its label.</param>
    /// <returns>The labelled table; the same one when nothing changes.</returns>
    public static Table MarkConfidential(Table table, IReadOnlyList<QueryToken> tokens, IReadOnlySet<string> confidential, bool showCounts = false)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        if (confidential.Count == 0 || !(Names(read, confidential) || read.Where((_, i) => IsStar(read, i)).Any()))
        {
            return table;
        }

        // Where each result column comes from: an item of the select list, or a * among them.
        var (items, end) = SelectList(read);
        items = HandsOn(read, end, confidential) ? null : items;
        var stars = items?.Select((item, i) => (item, i)).Where(each => IsStar(each.item, each.item.Count - 1)).Select(each => each.i).ToList() ?? [];

        // A read keeps a fixed number of columns, so in a cut result the last ones may be any after the *.
        var isCut = table.Columns.Count >= TableLimits.MaxColumns;
        bool IsSecret(int column)
        {
            if (items is null || (stars.Count == 0 ? items.Count != table.Columns.Count : items.Count - stars.Count > table.Columns.Count))
            {
                return true;
            }

            var fromEnd = table.Columns.Count - column;
            if (stars.Count == 0 || column < stars[0] || (!isCut && fromEnd < items.Count - stars[^1]))
            {
                var item = items[stars.Count == 0 || column < stars[0] ? column : items.Count - fromEnd];
                return Names(item, confidential) && !(showCounts && IsCount(item));
            }

            // From a *, or from an item between two: FOR JSON, XML and UNPIVOT give a value another column's name.
            return read.Exists(token => token.Is("FOR")) || Names([.. items[stars[0]..(isCut ? items.Count : stars[^1])].SelectMany(item => item)], confidential) || HasName(table.Columns[column].Name, confidential);
        }

        return TableLabels.Relabelled(table, (column, i) => IsSecret(i) ? Sensitivity.Confidential : column.Sensitivity);
    }

    private static bool Names(List<QueryToken> tokens, IReadOnlySet<string> names) => tokens.Where((_, i) => IsName(tokens, i, names)).Any();

    // SQLite also takes a text after a dot for a column's name (p.'email'), and SQL Server has $ROWGUID.
    private static bool IsName(List<QueryToken> tokens, int at, IReadOnlySet<string> names) => tokens[at] switch
    {
        { Kind: QueryTokenKind.Word or QueryTokenKind.QuotedName } token => names.Contains(token.Value),
        { Kind: QueryTokenKind.Text } token => at > 0 && tokens[at - 1].Text == "." && names.Contains(token.Value),
        { Kind: QueryTokenKind.Operator, Text: ['$', _, ..] } token => names.Contains(token.Text),
        _ => false,
    };

    // Whether FROM gives a Confidential column's values another name: as an argument (json_each(p.email), VALUES (p.email)),
    // in a PIVOT, or through a method (p.email.nodes(…)). The condition of a join only compares.
    private static bool HandsOn(List<QueryToken> read, int from, IReadOnlySet<string> names)
    {
        var (level, condition) = (0, -1);
        for (var i = from; i < read.Count; i++)
        {
            var token = read[i];
            level += token.Text == "(" ? 1 : token.Text == ")" ? -1 : 0;
            if (level == 0 && (token.Is("WHERE") || token.Is("GROUP") || token.Is("HAVING") || token.Is("ORDER")))
            {
                return false;
            }

            if (token.Is("ON") || (token.Is("USING") && i + 1 < read.Count && read[i + 1].Text == "("))
            {
                condition = level;
            }
            else if (level < condition || (level == condition && token.Text == ",") || token.Is("JOIN") || token.Is("APPLY") || token.Is("PIVOT") || token.Is("UNPIVOT"))
            {
                condition = -1;
            }
            else if (condition < 0 && IsName(read, i, names) && (level > 0 || (i + 1 < read.Count && read[i + 1].Text == ".")))
            {
                return true;
            }
        }

        return false;
    }

    // A read numbers the columns that have one name: email, email_2. One whose name has no letter it can use is named after
    // its place, which another query changes: it may be any such column.
    private static bool HasName(string column, IReadOnlySet<string> names) =>
        names.Contains(column) || (TableBuilder.IsPlace(column) && names.Any(TableBuilder.IsPlace)) || (column.LastIndexOf('_') is > 0 and var at && column[(at + 1)..].All(char.IsAsciiDigit) && names.Contains(column[..at]));

    // A * that stands for columns: not a multiplication, and not the one of COUNT(*).
    private static bool IsStar(List<QueryToken> tokens, int at)
    {
        if (at < 0 || tokens[at].Text != "*" || (at > 0 && tokens[at - 1].Text == "("))
        {
            return false;
        }

        return at == 0 || at == tokens.Count - 1 || tokens[at - 1].Text is "," or "." || tokens[at - 1].Is("SELECT") || tokens[at - 1].Is("DISTINCT") || tokens[at - 1].Is("ALL")
            || tokens[at + 1].Text is "," or ")" or ";" || tokens[at + 1].Is("FROM");
    }

    // COUNT(…) and nothing else, with or without its own name.
    private static bool IsCount(List<QueryToken> item)
    {
        if (item.Count < 4 || !item[0].Is("COUNT") || item[1].Text != "(")
        {
            return false;
        }

        var (level, at) = (0, 1);
        do
        {
            level += item[at].Text == "(" ? 1 : item[at].Text == ")" ? -1 : 0;
            at++;
        }
        while (at < item.Count && level > 0);
        at += at < item.Count && item[at].Is("AS") ? 1 : 0;
        return level == 0 && (at == item.Count || (at == item.Count - 1 && item[at].Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName or QueryTokenKind.Text));
    }

    /// <summary>The items of the one top-level <c>SELECT</c>, split at its commas.</summary>
    /// <param name="read">The query's tokens, without comments.</param>
    /// <returns>The items, <see langword="null"/> when the query has more than one <c>SELECT</c>, and where they end.</returns>
    internal static (List<List<QueryToken>>? Items, int End) SelectList(List<QueryToken> read)
    {
        var selects = read.Select((token, i) => (token, i)).Where(pair => pair.token.Is("SELECT")).Select(pair => pair.i).ToList();
        if (selects.Count != 1)
        {
            return (null, read.Count);
        }

        var at = selects[0] + 1;
        while (at < read.Count && (read[at].Is("DISTINCT") || read[at].Is("ALL")))
        {
            at++;
        }

        // Not SQLite's column named top.
        if (at + 1 < read.Count && read[at].Is("TOP") && (read[at + 1].Kind is QueryTokenKind.Number or QueryTokenKind.Parameter || read[at + 1].Text == "("))
        {
            // TOP 10, TOP (10) or TOP (@p1), with PERCENT or WITH TIES after it.
            at++;
            var depth = 0;
            do
            {
                depth += read[at].Text == "(" ? 1 : read[at].Text == ")" ? -1 : 0;
                at++;
            }
            while (at < read.Count && depth > 0);
            at += at < read.Count && read[at].Is("PERCENT") ? 1 : 0;
            at += at + 1 < read.Count && read[at].Is("WITH") && read[at + 1].Is("TIES") ? 2 : 0;
        }

        var items = new List<List<QueryToken>> { new() };
        var level = 0;
        for (; at < read.Count; at++)
        {
            var token = read[at];
            var isEnd = token.Is("FROM") && !read[at - 1].Is("DISTINCT"); // a IS DISTINCT FROM b
            if (level == 0 && (isEnd || token.Is("INTO") || token.Text == ";"))
            {
                break;
            }

            level += token.Text == "(" ? 1 : token.Text == ")" ? -1 : 0;
            if (level == 0 && token.Text == ",")
            {
                items.Add([]);
                continue;
            }

            items[^1].Add(token);
        }

        return (items, at);
    }
}
