using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>Finds the names a query reads its rows from: what follows <c>FROM</c>, <c>JOIN</c> or a comma between them.</summary>
internal static class QueryTables
{
    /// <summary>The names, as written, each once; also those of the query's own CTEs.</summary>
    /// <param name="tokens">The query's tokens, from its dialect.</param>
    /// <returns>The names in order, with their schema.</returns>
    public static IReadOnlyList<string> Of(IReadOnlyList<QueryToken> tokens)
    {
        var read = tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        var names = new List<string>();
        var (isList, isNext) = (false, false);
        var around = new Stack<bool>();
        for (var i = 0; i < read.Count; i++)
        {
            var token = read[i];
            if (token.Is("FROM") || token.Is("JOIN"))
            {
                (isList, isNext) = (true, true);
            }
            else if (isNext && token.Kind is QueryTokenKind.Word or QueryTokenKind.QuotedName or QueryTokenKind.Text && !token.Is("SELECT"))
            {
                var parts = new List<string> { token.Value };
                while (i + 2 < read.Count && read[i + 1].Text == ".")
                {
                    parts.Add(read[i += 2].Value);
                }

                names.Add(string.Join('.', parts));
                isNext = false;
            }
            else if (token.Text == ",")
            {
                isNext = isList;
            }
            else if (token.Text == "(")
            {
                around.Push(isList);
            }
            else
            {
                isNext = false;
                isList = token.Text == ")" && around.TryPop(out var before) ? before : isList && !(token.Is("SELECT") || token.Is("WHERE") || token.Is("ON") || token.Is("GROUP") || token.Is("ORDER") || token.Is("HAVING") || token.Is("UNION"));
            }
        }

        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
