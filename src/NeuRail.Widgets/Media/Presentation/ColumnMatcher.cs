using System.Text;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>How a DATA column found its header.</summary>
internal enum MatchKind
{
    /// <summary>The same text.</summary>
    Exact,

    /// <summary>The same ignoring case, spacing and <c>&gt;</c> for <c>›</c>.</summary>
    Insensitive,

    /// <summary>The closest header by words (a warning, FCH8105).</summary>
    Closest,

    /// <summary>No reasonable header (an error, FCH8103).</summary>
    None,
}

/// <summary>The header a DATA column matched.</summary>
/// <param name="Index">The header's index, or -1.</param>
/// <param name="Kind">How it matched.</param>
/// <param name="Score">0 to 1.</param>
/// <param name="Alternatives">Other candidates with their scores, best first.</param>
internal sealed record ColumnMatch(int Index, MatchKind Kind, double Score, IReadOnlyList<(string Name, double Score)> Alternatives);

/// <summary>
/// Matches a storyboard's column names to a sheet's headers (spec "Column matching"): exact, then insensitive, then the
/// closest by words. A closest match needs every word of one name in the other ("Region" → "Region Name"), so a typo such
/// as "Actul" is not a match but an error with the real headers and a suggestion.
/// </summary>
internal static class ColumnMatcher
{
    public static ColumnMatch Find(string wanted, IReadOnlyList<string> headers)
    {
        for (var i = 0; i < headers.Count; i++)
        {
            if (string.Equals(headers[i], wanted, StringComparison.Ordinal))
            {
                return new ColumnMatch(i, MatchKind.Exact, 1, []);
            }
        }

        var normalized = Normalize(wanted);
        for (var i = 0; i < headers.Count; i++)
        {
            if (Normalize(headers[i]) == normalized)
            {
                return new ColumnMatch(i, MatchKind.Insensitive, 1, []);
            }
        }

        var tokens = Tokens(wanted);
        var scored = headers.Select((header, index) => (Index: index, Name: header, Score: Overlap(tokens, Tokens(header))))
            .Where(candidate => candidate.Score > 0).OrderByDescending(candidate => candidate.Score).ThenBy(candidate => candidate.Index).ToList();
        if (scored.Count == 0)
        {
            return new ColumnMatch(-1, MatchKind.None, 0, []);
        }

        return new ColumnMatch(scored[0].Index, MatchKind.Closest, scored[0].Score, [.. scored.Skip(1).Take(4).Select(candidate => (candidate.Name, candidate.Score))]);
    }

    /// <summary>The header closest by spelling, for a "did you mean" hint, or null when none is close.</summary>
    public static string? Suggest(string wanted, IReadOnlyList<string> headers)
    {
        var normalized = Normalize(wanted);
        var best = headers.Select(header => (Header: header, Distance: Distance(normalized, Normalize(header))))
            .OrderBy(candidate => candidate.Distance).FirstOrDefault();
        return best.Header is not null && best.Distance <= Math.Max(2, normalized.Length / 4) ? best.Header : null;
    }

    /// <summary>Lower case, <c>&gt;</c> as <c>›</c>, one space between words and around <c>›</c>.</summary>
    public static string Normalize(string text)
    {
        var parts = text.Replace('>', '›').Split('›').Select(part => string.Join(' ', part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        return string.Join(" › ", parts).ToLowerInvariant();
    }

    private static HashSet<string> Tokens(string text)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var current = new StringBuilder();
        foreach (var character in text.ToLowerInvariant().Append(' '))
        {
            if (char.IsLetterOrDigit(character))
            {
                current.Append(character);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }

        return tokens;
    }

    // Jaccard overlap when one name's words are all in the other's; 0 otherwise.
    private static double Overlap(HashSet<string> wanted, HashSet<string> header)
    {
        if (wanted.Count == 0 || header.Count == 0 || !(wanted.IsSubsetOf(header) || header.IsSubsetOf(wanted)))
        {
            return 0;
        }

        return (double)wanted.Intersect(header).Count() / wanted.Union(header).Count();
    }

    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            previous = current;
        }

        return previous[b.Length];
    }
}
