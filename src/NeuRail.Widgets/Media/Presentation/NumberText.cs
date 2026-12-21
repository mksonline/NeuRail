using System.Globalization;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>
/// Numbers as a slide shows them: by the cell's number format (money, percent, decimals), and compact for notes and
/// headlines ($1.2M, 15%). One format per chart (spec "Building charts and tables").
/// </summary>
internal static class NumberText
{
    /// <summary>A value by an Excel number format code: <c>$#,##0</c>, <c>0%</c>, <c>0.0</c>; plain with thousands separators otherwise.</summary>
    public static string Format(decimal? value, string? format)
    {
        if (value is not { } number)
        {
            return string.Empty;
        }

        var code = format ?? string.Empty;
        var decimals = Decimals(code);
        if (code.Contains('%', StringComparison.Ordinal))
        {
            return (number * 100).ToString("N" + decimals, CultureInfo.InvariantCulture) + "%";
        }

        var symbol = Symbol(code);
        var text = Math.Abs(number).ToString("N" + (format is null ? Natural(number) : decimals), CultureInfo.InvariantCulture);
        return (number < 0 ? "-" : string.Empty) + symbol + text;
    }

    /// <summary>A compact value for speech-friendly text: <c>$1.2M</c>, <c>15%</c>, <c>4,500</c>.</summary>
    public static string Compact(decimal value, string? format)
    {
        var code = format ?? string.Empty;
        if (code.Contains('%', StringComparison.Ordinal))
        {
            return (value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";
        }

        var symbol = Symbol(code);
        var magnitude = Math.Abs(value);
        var (scaled, suffix) = magnitude >= 1_000_000_000m ? (value / 1_000_000_000m, "B")
            : magnitude >= 1_000_000m ? (value / 1_000_000m, "M")
            : magnitude >= 10_000m ? (value / 1_000m, "K")
            : (value, string.Empty);
        var digits = suffix.Length > 0 ? scaled.ToString("0.#", CultureInfo.InvariantCulture) : scaled.ToString(Math.Abs(scaled) >= 100 ? "#,##0" : "#,##0.##", CultureInfo.InvariantCulture);
        return (value < 0 ? "-" : string.Empty) + symbol + digits.TrimStart('-') + suffix;
    }

    private static int Natural(decimal number) => number == decimal.Truncate(number) ? 0 : 2;

    private static int Decimals(string code)
    {
        var dot = code.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return 0;
        }

        var count = 0;
        for (var i = dot + 1; i < code.Length && code[i] is '0' or '#'; i++)
        {
            count++;
        }

        return count;
    }

    private static string Symbol(string code) =>
        code.Contains('$', StringComparison.Ordinal) ? "$"
        : code.Contains('€', StringComparison.Ordinal) ? "€"
        : code.Contains('£', StringComparison.Ordinal) ? "£"
        : string.Empty;
}
