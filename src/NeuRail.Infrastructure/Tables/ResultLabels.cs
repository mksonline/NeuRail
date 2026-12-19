using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Labels a written query's result columns by where their values come from, not by their names (redaction at the
/// source, DEC-079): <c>SELECT email AS name</c> must not take <c>name</c>'s label. A value can only come from a column
/// the query names, so when it names no Confidential column nothing changes. Otherwise, in a single plain
/// <c>SELECT</c>, each result column whose expression names a Confidential column is Confidential; with more than one
/// <c>SELECT</c> (a CTE, a subquery, a <c>UNION</c>) or a select list that can't be matched to the result, every column
/// is (fail closed).
/// </summary>
internal static class ResultLabels
{
    /// <summary>The table with the result columns that may hold Confidential values labelled Confidential.</summary>
    /// <param name="table">The result.</param>
    /// <param name="tokens">The query's tokens, from its dialect.</param>
    /// <param name="confidential">The Confidential columns of the things the query may read.</param>
    /// <returns>The labelled table; the same one when nothing changes.</returns>
    public static Table MarkConfidential(Table table, IReadOnlyList<QueryToken> tokens, IReadOnlySet<string> confidential)
    {
        var names = tokens.Where(token => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName).ToList();
        if (confidential.Count == 0 || !names.Exists(token => confidential.Contains(token.Value)))
        {
            return table;
        }

        var items = SelectList(tokens);
        var secret = table.Columns.Select((_, i) =>
            items is null || items.Count != table.Columns.Count
            || items[i].Exists(token => token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName && confidential.Contains(token.Value))).ToList();
        if (!secret.Contains(true))
        {
            return table;
        }

        var columns = table.Columns.Select((column, i) => secret[i] ? column with { Sensitivity = Sensitivity.Confidential } : column).ToList();
        return new Table(table.Name, columns, table.Rows, table.Sources) { Truncated = table.Truncated };
    }

    // The items of the one top-level SELECT, split at its commas; null when the query has more than one SELECT.
    private static List<List<QueryToken>>? SelectList(IReadOnlyList<QueryToken> tokens)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        var selects = read.Select((token, i) => (token, i)).Where(pair => pair.token.Is("SELECT")).Select(pair => pair.i).ToList();
        if (selects.Count != 1)
        {
            return null;
        }

        var at = selects[0] + 1;
        while (at < read.Count && (read[at].Is("DISTINCT") || read[at].Is("ALL")))
        {
            at++;
        }

        if (at < read.Count && read[at].Is("TOP"))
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
            while (at < read.Count && (read[at].Is("PERCENT") || read[at].Is("WITH") || read[at].Is("TIES")))
            {
                at++;
            }
        }

        var items = new List<List<QueryToken>> { new() };
        var level = 0;
        for (; at < read.Count; at++)
        {
            var token = read[at];
            if (level == 0 && (token.Is("FROM") || token.Is("INTO") || token.Text == ";"))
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

        return items;
    }
}
