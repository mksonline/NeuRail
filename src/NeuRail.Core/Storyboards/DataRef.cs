using System.Text;

namespace NeuRail.Core.Storyboards;

/// <summary>
/// A DATA line: <c>Sales › Orders: Quarter, Revenue › Actual</c> names a source alias, a sheet (or an Excel Table or named
/// range) and the columns used, sub-columns joined with <c>›</c>. <c>&gt;</c> is accepted for <c>›</c>, and a column whose
/// name holds a comma or <c>›</c> is written in double quotes (G2).
/// </summary>
/// <param name="Alias">The source's short name from SOURCES.</param>
/// <param name="Sheet">The sheet, Excel Table or named range.</param>
/// <param name="Columns">The columns, each as its parts joined by <see cref="Separator"/>.</param>
/// <param name="Line">The 1-based line.</param>
public sealed record DataRef(string Alias, string Sheet, IReadOnlyList<string> Columns, int Line)
{
    /// <summary>How the parts of a multi-row header are joined: <c>Revenue › Actual</c>.</summary>
    public const string Separator = " › ";

    /// <summary>The line as NeuRail writes it, for messages and the manifest.</summary>
    public override string ToString() => $"{Alias}{Separator}{Sheet}: {string.Join(", ", Columns)}";

    /// <summary>Reads a DATA line.</summary>
    /// <param name="text">The text after <c>DATA:</c>.</param>
    /// <param name="line">The 1-based line, kept on the result.</param>
    /// <param name="result">The reference, when it reads.</param>
    /// <param name="error">What is wrong, when it doesn't.</param>
    /// <returns>Whether it reads.</returns>
    public static bool TryParse(string text, int line, out DataRef? result, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        result = null;
        var colon = IndexOutsideQuotes(text, ':');
        if (colon < 0)
        {
            error = "a DATA line needs a colon before its columns: Source › Sheet: column, column.";
            return false;
        }

        var head = Split(text[..colon], '›');
        if (head.Count < 2 || head.Any(part => part.Length == 0))
        {
            error = "a DATA line starts with the source and the sheet: Source › Sheet.";
            return false;
        }

        var columns = new List<string>();
        foreach (var column in Split(text[(colon + 1)..], ','))
        {
            var parts = Split(column, '›');
            if (parts.Count == 0 || parts.Any(part => part.Length == 0))
            {
                error = $"the column \"{column.Trim()}\" is empty or has an empty part.";
                return false;
            }

            columns.Add(string.Join(Separator, parts));
        }

        if (columns.Count == 0)
        {
            error = "a DATA line names at least one column after the colon.";
            return false;
        }

        result = new DataRef(head[0], string.Join(Separator, head.Skip(1)), columns, line);
        error = null;
        return true;
    }

    // Splits at a separator outside double quotes, after reading '>' as '›'; parts are trimmed and unquoted.
    internal static List<string> Split(string text, char separator)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var wasQuoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (character == '"')
            {
                quoted = !quoted;
                wasQuoted = true;
                continue;
            }

            if (!quoted && separator == '›' && character == '>' && (i == 0 || text[i - 1] != '-'))
            {
                character = '›';
            }

            if (!quoted && character == separator)
            {
                parts.Add(wasQuoted ? current.ToString() : current.ToString().Trim());
                current.Clear();
                wasQuoted = false;
                continue;
            }

            if (wasQuoted && !quoted && char.IsWhiteSpace(character))
            {
                continue;
            }

            current.Append(character);
        }

        var last = wasQuoted ? current.ToString() : current.ToString().Trim();
        if (last.Length > 0 || parts.Count > 0)
        {
            parts.Add(last);
        }

        return parts;
    }

    private static int IndexOutsideQuotes(string text, char wanted)
    {
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && text[i] == wanted)
            {
                return i;
            }
        }

        return -1;
    }
}
