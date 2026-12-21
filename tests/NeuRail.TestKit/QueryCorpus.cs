using System.Text;

namespace NeuRail.TestKit;

/// <summary>
/// QueryGuard's corpora (DEC-075): queries each dialect must allow and queries it must refuse, with the error code, kept
/// as data files in <c>Fixtures/QueryGuard</c> so new bypasses are added as one line.
/// </summary>
public static class QueryCorpus
{
    /// <summary>The outcome of a query the guard must let through (warnings allowed).</summary>
    public const string Allowed = "ok";

    /// <summary>Reads a dialect's corpus.</summary>
    /// <param name="dialect">The dialect's id, such as <c>sqlite</c> or <c>sqlserver</c>.</param>
    /// <returns>Each case: <see cref="Allowed"/> or the expected error code, and the query.</returns>
    public static IReadOnlyList<(string Expected, string Query)> Read(string dialect)
    {
        var cases = new List<(string, string)>();
        foreach (var line in Fixtures.ReadFile($"QueryGuard.{dialect}.corpus.txt").Split('\n'))
        {
            var text = line.TrimEnd('\r');
            var tab = text.IndexOf('\t', StringComparison.Ordinal);
            if (text.StartsWith('#') || tab < 0)
            {
                continue;
            }

            cases.Add((text[..tab], Unescape(text[(tab + 1)..])));
        }

        return cases;
    }

    /// <summary>A dialect's queries the guard must allow.</summary>
    /// <param name="dialect">The dialect's id.</param>
    /// <returns>The queries.</returns>
    public static IEnumerable<string> AllowedQueries(string dialect) =>
        Read(dialect).Where(each => each.Expected == Allowed).Select(each => each.Query);

    /// <summary>A dialect's queries the guard must refuse, with the expected code.</summary>
    /// <param name="dialect">The dialect's id.</param>
    /// <returns>The code and the query.</returns>
    public static IEnumerable<(string Code, string Query)> RefusedQueries(string dialect) =>
        Read(dialect).Where(each => each.Expected != Allowed);

    private static string Unescape(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                result.Append(text[i] switch { 'n' => '\n', 't' => '\t', _ => text[i] });
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }
}
