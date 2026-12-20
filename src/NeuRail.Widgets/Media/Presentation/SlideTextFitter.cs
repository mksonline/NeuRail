namespace NeuRail.Widgets.Media.Presentation;

/// <summary>
/// Keeps slide text within the spec's limits (headline 12 words, up to 5 bullets of up to 12 words): longer text is
/// shortened, never shrunk; each cut is reported with the original (FCH8202), which goes to the warning and the manifest,
/// never the notes (§12 G3).
/// </summary>
internal static class SlideTextFitter
{
    public const int MaxHeadlineWords = 12;
    public const int MaxBullets = 5;
    public const int MaxBulletWords = 12;

    private static readonly HashSet<string> Weak = new(StringComparer.OrdinalIgnoreCase) { "a", "an", "and", "as", "at", "by", "for", "from", "in", "of", "on", "or", "the", "to", "with", "while", "but", "that", "which", "after", "before", "into", "over", "than", "under", "via" };

    /// <summary>The headline within the limit, and the original when it was cut.</summary>
    public static (string Text, string? Original) Headline(string text) => Words(text.Trim().TrimEnd('.'), MaxHeadlineWords);

    /// <summary>The bullets within the limits, and the originals that were cut or dropped.</summary>
    public static (IReadOnlyList<string> Bullets, IReadOnlyList<string> Originals) Bullets(IEnumerable<string> bullets)
    {
        var kept = new List<string>();
        var originals = new List<string>();
        foreach (var bullet in bullets.Where(bullet => bullet.Trim().Length > 0))
        {
            if (kept.Count == MaxBullets)
            {
                originals.Add(bullet.Trim());
                continue;
            }

            var (text, original) = Words(bullet.Trim(), MaxBulletWords);
            kept.Add(text);
            if (original is not null)
            {
                originals.Add(original);
            }
        }

        return (kept, originals);
    }

    // At most max words, cut before a trailing weak word or after a clause ending; null original when nothing was cut.
    private static (string Text, string? Original) Words(string text, int max)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= max)
        {
            return (string.Join(' ', words), null);
        }

        var cut = words.Take(max).ToList();
        var clause = cut.FindLastIndex(word => word.EndsWith(',') || word.EndsWith(';') || word.EndsWith(':'));
        if (clause >= max / 2)
        {
            cut = cut.Take(clause + 1).ToList();
        }

        while (cut.Count > 1 && (Weak.Contains(cut[^1].TrimEnd(',', ';', ':')) || cut[^1] is "–" or "—" or "-"))
        {
            cut.RemoveAt(cut.Count - 1);
        }

        return (string.Join(' ', cut).TrimEnd(',', ';', ':'), text);
    }
}
