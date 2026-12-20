using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>
/// Notes as a voice says them (spec "Speaker notes", §12 G11), for English (<c>en-*</c>): money ($1.2M → 1.2 million
/// dollars), percentages (12% → twelve percent), large numbers (4,500,000 → 4.5 million), quarters (Q3 → Q three) and
/// the en dash as a pause. Other languages keep the display text.
/// </summary>
internal static partial class SpokenText
{
    private static readonly string[] Units = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>Whether the language is one this class speaks.</summary>
    public static bool Speaks(string? language) => language is null || language.Length == 0 || language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>The spoken form of a display text, or the text itself for a language other than English.</summary>
    public static string Of(string display, string? language)
    {
        ArgumentNullException.ThrowIfNull(display);
        if (!Speaks(language))
        {
            return display;
        }

        var text = MoneyPattern().Replace(display, match =>
        {
            var currency = match.Groups["sym"].Value switch { "€" => "euros", "£" => "pounds", _ => "dollars" };
            var amount = Amount(match.Groups["num"].Value, match.Groups["suffix"].Value);
            return $"{amount} {currency}";
        });
        text = PercentPattern().Replace(text, match => $"{Number(match.Groups["num"].Value)} percent");
        text = ScaledPattern().Replace(text, match => Amount(match.Groups["num"].Value, match.Groups["suffix"].Value));
        text = LargePattern().Replace(text, match => Large(match.Value));
        text = QuarterPattern().Replace(text, match => "Q " + Units[int.Parse(match.Groups["q"].Value, CultureInfo.InvariantCulture)]);
        text = DashPattern().Replace(text, ", ");
        return text;
    }

    /// <summary>A whole number under 100 in words; others as digits.</summary>
    internal static string Number(string digits)
    {
        if (!decimal.TryParse(digits.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return digits;
        }

        if (value != decimal.Truncate(value) || value < 0 || value >= 100)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        var n = (int)value;
        return n < 20 ? Units[n] : Tens[n / 10] + (n % 10 == 0 ? string.Empty : "-" + Units[n % 10]);
    }

    private static string Amount(string digits, string suffix)
    {
        var word = suffix.ToUpperInvariant() switch { "K" => " thousand", "M" => " million", "B" or "BN" => " billion", _ => string.Empty };
        return word.Length == 0 && digits.Replace(",", string.Empty, StringComparison.Ordinal).Length >= 7 ? Large(digits) : digits.Replace(",", string.Empty, StringComparison.Ordinal) + word;
    }

    private static string Large(string digits)
    {
        if (!decimal.TryParse(digits.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return digits;
        }

        var (scaled, word) = value >= 1_000_000_000m ? (value / 1_000_000_000m, "billion") : (value / 1_000_000m, "million");
        return scaled.ToString("0.#", CultureInfo.InvariantCulture) + " " + word;
    }

    [GeneratedRegex(@"(?<sym>[$€£])\s?(?<num>\d[\d,]*(?:\.\d+)?)(?:\s?(?<suffix>bn|[KMB])\b)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MoneyPattern();

    [GeneratedRegex(@"(?<num>\d+(?:\.\d+)?)\s?%", RegexOptions.CultureInvariant)]
    private static partial Regex PercentPattern();

    [GeneratedRegex(@"\b(?<num>\d+(?:\.\d+)?)(?<suffix>[KMB])\b", RegexOptions.CultureInvariant)]
    private static partial Regex ScaledPattern();

    [GeneratedRegex(@"\b\d{1,3}(?:,\d{3}){2,}\b|\b\d{7,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex LargePattern();

    [GeneratedRegex(@"\bQ(?<q>[1-4])\b", RegexOptions.CultureInvariant)]
    private static partial Regex QuarterPattern();

    [GeneratedRegex(@"\s+[–—]\s+", RegexOptions.CultureInvariant)]
    private static partial Regex DashPattern();
}
