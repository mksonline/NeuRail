using System.Globalization;

namespace NeuRail.Core.Storyboards;

/// <summary>What an ON line points at.</summary>
public enum ElementKind
{
    /// <summary>The slide's headline: <c>title</c>.</summary>
    Title,

    /// <summary>A chart, or one category of it: <c>chart</c>, <c>chart 2</c>, <c>chart › Q3</c>.</summary>
    Chart,

    /// <summary>A table, or one row of it: <c>table</c>, <c>table › Ontario</c>.</summary>
    Table,

    /// <summary>A CONTENT line: <c>point 2</c>.</summary>
    Point,

    /// <summary>An image by its short name: <c>warehouse</c>.</summary>
    Image,

    /// <summary>A diagram box by its label: <c>box › API Gateway</c>.</summary>
    Box,

    /// <summary>A diagram arrow by its ends: <c>arrow › Portal → API Gateway</c>.</summary>
    Arrow,
}

/// <summary>An ON reference to a slide element, as written; the widget resolves it against the slide (FCH8201).</summary>
/// <param name="Kind">What it points at.</param>
/// <param name="Index">The 1-based chart, table or point number (1 when a chart or table has none).</param>
/// <param name="Part">A chart's category, a table's row, a box's label, an arrow's start, or an image's alias.</param>
/// <param name="To">An arrow's end.</param>
public sealed record ElementRef(ElementKind Kind, int Index = 1, string? Part = null, string? To = null)
{
    /// <summary>The id the deck package uses: <c>title</c>, <c>chart1</c>, <c>chart1&gt;Q3</c>, <c>point2</c>, an image's alias,
    /// <c>box&gt;API Gateway</c>, <c>arrow&gt;Portal&gt;API Gateway</c> (boxes and arrows get numbered ids once resolved).</summary>
    public string Id => Kind switch
    {
        ElementKind.Title => "title",
        ElementKind.Chart => Part is null ? $"chart{Index}" : $"chart{Index}>{Part}",
        ElementKind.Table => Part is null ? $"table{Index}" : $"table{Index}>{Part}",
        ElementKind.Point => $"point{Index}",
        ElementKind.Image => Part!,
        ElementKind.Box => $"box>{Part}",
        _ => $"arrow>{Part}>{To}",
    };

    /// <summary>The element this reference sits in: <c>chart1</c> for <c>chart1&gt;Q3</c>; the same id otherwise.</summary>
    public string ElementId => Kind switch
    {
        ElementKind.Chart => $"chart{Index}",
        ElementKind.Table => $"table{Index}",
        _ => Id,
    };

    /// <summary>Reads an ON reference. <c>&gt;</c> is accepted for <c>›</c> and <c>-&gt;</c> for <c>→</c>.</summary>
    /// <param name="text">The text after <c>ON:</c>.</param>
    /// <param name="result">The reference, when it reads.</param>
    /// <param name="error">What is wrong, when it doesn't.</param>
    /// <returns>Whether it reads.</returns>
    public static bool TryParse(string text, out ElementRef? result, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        result = null;
        error = null;
        var normalized = text.Replace("->", "→", StringComparison.Ordinal).Trim();
        var parts = DataRef.Split(normalized, '›');
        if (parts.Count == 0 || parts.Any(part => part.Length == 0))
        {
            error = "ON names a slide part: title, chart, chart › Q3, point 2, an image's short name, box › label or arrow › from → to.";
            return false;
        }

        var (word, number) = WordAndNumber(parts[0]);
        var rest = parts.Count > 1 ? string.Join(DataRef.Separator, parts.Skip(1)) : null;
        switch (word)
        {
            case "title" when number is null && rest is null:
                result = new ElementRef(ElementKind.Title);
                return true;
            case "chart":
            case "table":
                result = new ElementRef(word == "chart" ? ElementKind.Chart : ElementKind.Table, number ?? 1, rest);
                return true;
            case "point" when rest is null:
                if (number is null)
                {
                    error = "ON: point needs its number, such as point 2.";
                    return false;
                }

                result = new ElementRef(ElementKind.Point, number.Value);
                return true;
            case "box" when number is null:
                if (rest is null)
                {
                    error = "ON: box needs a label, such as box › API Gateway.";
                    return false;
                }

                result = new ElementRef(ElementKind.Box, 1, rest);
                return true;
            case "arrow" when number is null:
                var ends = rest?.Split('→', StringSplitOptions.TrimEntries);
                if (ends is not { Length: 2 } || ends.Any(end => end.Length == 0))
                {
                    error = "ON: arrow needs its two ends, such as arrow › Portal → API Gateway.";
                    return false;
                }

                result = new ElementRef(ElementKind.Arrow, 1, ends[0], ends[1]);
                return true;
        }

        if (parts.Count > 1 || parts[0].Contains('→', StringComparison.Ordinal))
        {
            error = $"ON: \"{text.Trim()}\" isn't a slide part NeuRail knows.";
            return false;
        }

        result = new ElementRef(ElementKind.Image, 1, parts[0]);
        return true;
    }

    // "chart 2" or "chart2" → ("chart", 2); "warehouse" → ("warehouse", null); words are lower-cased.
    private static (string Word, int? Number) WordAndNumber(string text)
    {
        var trimmed = text.Trim();
        var end = trimmed.Length;
        while (end > 0 && char.IsAsciiDigit(trimmed[end - 1]))
        {
            end--;
        }

        var word = trimmed[..end].Trim().ToLowerInvariant();
        if (end < trimmed.Length && word is "chart" or "table" or "point" or "box" or "arrow" or "title"
            && int.TryParse(trimmed[end..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and < 1000)
        {
            return (word, number);
        }

        return (trimmed.ToLowerInvariant(), null);
    }
}
