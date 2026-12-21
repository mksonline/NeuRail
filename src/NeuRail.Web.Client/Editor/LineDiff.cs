namespace NeuRail.Web.Client.Editor;

/// <summary>
/// A line diff between two versions of an artifact (spec §9 versions), by longest common subsequence. Large inputs are
/// refused rather than slowing the browser.
/// </summary>
public static class LineDiff
{
    /// <summary>The most lines each side may have.</summary>
    public const int MaxLines = 2000;

    /// <summary>Compares two texts line by line.</summary>
    /// <param name="before">The older text.</param>
    /// <param name="after">The newer text.</param>
    /// <returns>The lines in order, each kept, removed or added; <see langword="null"/> when either side is too long.</returns>
    public static IReadOnlyList<DiffLine>? Compare(string before, string after)
    {
        var a = Split(before);
        var b = Split(after);
        if (a.Length > MaxLines || b.Length > MaxLines)
        {
            return null;
        }

        // Lengths of the longest common subsequences of the suffixes.
        var lengths = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                lengths[i, j] = a[i] == b[j] ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        var lines = new List<DiffLine>();
        int x = 0, y = 0;
        while (x < a.Length && y < b.Length)
        {
            if (a[x] == b[y])
            {
                lines.Add(new DiffLine(DiffKind.Same, a[x]));
                x++;
                y++;
            }
            else if (lengths[x + 1, y] >= lengths[x, y + 1])
            {
                lines.Add(new DiffLine(DiffKind.Removed, a[x++]));
            }
            else
            {
                lines.Add(new DiffLine(DiffKind.Added, b[y++]));
            }
        }

        lines.AddRange(a.Skip(x).Select(line => new DiffLine(DiffKind.Removed, line)));
        lines.AddRange(b.Skip(y).Select(line => new DiffLine(DiffKind.Added, line)));
        return lines;
    }

    private static string[] Split(string text) => text.ReplaceLineEndings("\n").Split('\n');
}

/// <summary>One line of a <see cref="LineDiff"/>.</summary>
/// <param name="Kind">Kept, removed or added.</param>
/// <param name="Text">The line.</param>
public sealed record DiffLine(DiffKind Kind, string Text);

/// <summary>What happened to a line between two versions.</summary>
public enum DiffKind
{
    /// <summary>In both.</summary>
    Same,

    /// <summary>Only in the older one.</summary>
    Removed,

    /// <summary>Only in the newer one.</summary>
    Added,
}
