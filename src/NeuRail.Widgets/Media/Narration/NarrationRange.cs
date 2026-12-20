using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>What Part to narrate counts in.</summary>
internal enum RangeUnit
{
    /// <summary>Slides of a deck or a PowerPoint document.</summary>
    Slides,

    /// <summary>Pages of a PDF.</summary>
    Pages,

    /// <summary>Chapters, counted from 1.</summary>
    Chapters,
}

/// <summary>
/// Part to narrate (spec "range"): <c>slides 3-6</c>, <c>pages:1-10</c>, <c>chapters 2, 4-5</c>; a colon or a space after
/// the unit, a hyphen or an en dash in ranges, commas between parts. Empty means everything.
/// </summary>
/// <param name="Unit">What it counts.</param>
/// <param name="Spans">The inclusive spans, as written.</param>
internal sealed partial record NarrationRange(RangeUnit Unit, IReadOnlyList<(int From, int To)> Spans)
{
    /// <summary>The highest number a range may name.</summary>
    public const int MaxNumber = 10000;

    /// <summary>Whether a number is inside the range.</summary>
    /// <param name="number">The number.</param>
    /// <returns>True when it is.</returns>
    public bool Contains(int number) => Spans.Any(span => number >= span.From && number <= span.To);

    /// <summary>The range as written back, such as <c>slides 3-6, 8</c>.</summary>
    /// <returns>The text.</returns>
    public override string ToString() =>
        $"{Unit.ToString().ToLowerInvariant()} {string.Join(", ", Spans.Select(span => span.From == span.To ? span.From.ToString(CultureInfo.InvariantCulture) : $"{span.From}-{span.To}"))}";

    /// <summary>Reads Part to narrate.</summary>
    /// <param name="text">The text; empty for everything.</param>
    /// <param name="range">The range, or null for everything.</param>
    /// <returns>True when the text is empty or reads as a range.</returns>
    public static bool TryParse(string? text, out NarrationRange? range)
    {
        range = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (text.Length > 200 || RangePattern().Match(text.Trim()) is not { Success: true } match)
        {
            return false;
        }

        var unit = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "slide" or "slides" => RangeUnit.Slides,
            "page" or "pages" => RangeUnit.Pages,
            _ => RangeUnit.Chapters,
        };
        var spans = new List<(int, int)>();
        foreach (var part in match.Groups["list"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Split(['-', '–', '—'], StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var to) || from < 1 || to < from || to > MaxNumber)
            {
                return false;
            }

            spans.Add((from, to));
        }

        range = spans.Count == 0 ? null : new NarrationRange(unit, spans);
        return range is not null;
    }

    [GeneratedRegex(@"^(?<unit>slides?|pages?|chapters?)\s*[:\s]\s*(?<list>[\d\s,\-–—]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RangePattern();
}
