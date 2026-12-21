using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// Speaks a table's point in one or two sentences, never cell by cell (spec "Tables"): the first numeric column's largest
/// and smallest rows, and a trend when the first column reads as time (years, quarters, months). Values are said as the
/// cells write them, so every number is the document's own.
/// </summary>
internal static partial class TableSpeech
{
    /// <summary>The most rows looked at.</summary>
    public const int MaxRows = 500;

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>The sentences for a table.</summary>
    /// <param name="rows">The rows, the header first.</param>
    /// <param name="caption">The table's caption, or null.</param>
    /// <returns>One or two sentences.</returns>
    public static List<string> Describe(IReadOnlyList<IReadOnlyList<string>> rows, string? caption)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var named = Named(caption);
        if (rows.Count < 2)
        {
            return [$"{named} has no rows."];
        }

        var header = rows[0];
        var data = rows.Skip(1).Take(MaxRows).Where(row => row.Any(cell => !string.IsNullOrWhiteSpace(cell))).ToList();
        var width = header.Count;
        int? label = null, value = null;
        for (var column = 0; column < width; column++)
        {
            var cells = data.Select(row => column < row.Count ? row[column].Trim() : string.Empty).Where(cell => cell.Length > 0).ToList();
            var numeric = cells.Count > 0 && cells.All(cell => Number(cell) is not null);
            if ((!numeric || cells.All(IsTime)) && label is null)
            {
                label = column;
            }
            else if (numeric && value is null && column != label)
            {
                value = column;
            }
        }

        if (value is not { } v || data.Count == 0)
        {
            var names = Join([.. header.Where(cell => !string.IsNullOrWhiteSpace(cell)).Take(6).Select(cell => cell.Trim())]);
            return [$"{named} lists {data.Count} {(data.Count == 1 ? "row" : "rows")}{(names.Length > 0 ? $" of {names}" : string.Empty)}."];
        }

        var l = label ?? -1;
        string Label(IReadOnlyList<string> row) => l >= 0 && l < row.Count && row[l].Trim().Length > 0 ? row[l].Trim() : $"row {data.IndexOf(row) + 1}";
        string Cell(IReadOnlyList<string> row) => v < row.Count ? row[v].Trim() : string.Empty;
        var rowsWithValues = data.Where(row => Number(Cell(row)) is not null).ToList();
        var valueName = Header(header, v, "the values");
        var labelName = l >= 0 ? Header(header, l, "row") : "row";
        var max = rowsWithValues.MaxBy(row => Number(Cell(row))!.Value)!;
        var min = rowsWithValues.MinBy(row => Number(Cell(row))!.Value)!;
        var sentences = new List<string>
        {
            rowsWithValues.Count == 1
                ? $"{named} gives {valueName} for {Label(max)}: {Cell(max)}."
                : $"{named} compares {valueName} by {labelName}: {Label(max)} is highest at {Cell(max)}, and {Label(min)} lowest at {Cell(min)}.",
        };
        if (l >= 0 && rowsWithValues.Count >= 3 && rowsWithValues.All(row => IsTime(Label(row))))
        {
            var first = rowsWithValues[0];
            var last = rowsWithValues[^1];
            var direction = Number(Cell(last)) > Number(Cell(first)) ? "rises" : Number(Cell(last)) < Number(Cell(first)) ? "falls" : "ends where it started,";
            sentences.Add(direction.EndsWith(',')
                ? $"{NarrationSpeech.Capitalize(valueName)} {direction} at {Cell(last)} in {Label(last)}."
                : $"{NarrationSpeech.Capitalize(valueName)} {direction} from {Cell(first)} in {Label(first)} to {Cell(last)} in {Label(last)}.");
        }

        return sentences;
    }

    /// <summary>How the table is named: "Table 1, Visits by region," from a numbered caption, else "The table" and the caption in quotes.</summary>
    /// <param name="caption">The caption, or null.</param>
    /// <returns>The name, to start a sentence.</returns>
    internal static string Named(string? caption)
    {
        if (string.IsNullOrWhiteSpace(caption))
        {
            return "The table";
        }

        var text = caption.Trim().TrimEnd('.');
        var numbered = NumberedCaptionPattern().Match(text);
        if (!numbered.Success)
        {
            return $"The table \"{text}\"";
        }

        var rest = numbered.Groups["rest"].Value.Trim();
        return rest.Length == 0 ? numbered.Groups["name"].Value : $"{numbered.Groups["name"].Value}, {rest},";
    }

    /// <summary>A cell's number: digits with commas, a decimal part, a currency sign, a percent or a K/M/B suffix.</summary>
    /// <param name="cell">The cell's text.</param>
    /// <returns>The value, or null when it isn't a number.</returns>
    internal static decimal? Number(string cell)
    {
        if (NumberPattern().Match(cell.Trim()) is not { Success: true } match
            || !decimal.TryParse(match.Groups["n"].Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        var scale = match.Groups["s"].Value.ToUpperInvariant() switch { "K" => 1_000m, "M" => 1_000_000m, "B" or "BN" => 1_000_000_000m, _ => 1m };
        return (match.Groups["neg"].Success ? -number : number) * scale;
    }

    private static bool IsTime(string label)
    {
        var text = label.Trim().ToLowerInvariant();
        return YearPattern().IsMatch(text) || QuarterPattern().IsMatch(text) || Months.Any(month => text.StartsWith(month, StringComparison.Ordinal));
    }

    private static string Header(IReadOnlyList<string> header, int column, string fallback) =>
        column < header.Count && header[column].Trim().Length > 0 ? header[column].Trim() : fallback;

    private static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };

    [GeneratedRegex(@"^(?<neg>[-−])?[$€£]?\s?(?<n>\d[\d,]*(?:\.\d+)?)\s?(?<s>%|bn|[KMB])?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^(19|20)\d\d$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex YearPattern();

    [GeneratedRegex(@"^q[1-4](\s*(19|20)\d\d)?$|^(19|20)\d\d\s*q[1-4]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex QuarterPattern();

    [GeneratedRegex(@"^(?<name>Table\s+\d{1,3})[.:]?\s*(?<rest>.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex NumberedCaptionPattern();
}
