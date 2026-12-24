using System.Globalization;
using NeuRail.Core.Data;

namespace NeuRail.Core.Ontology;

/// <summary>
/// How a link's value is compared with the identifier it looks for: numbers by value, so <c>7</c>, <c>7.0</c> and the text
/// <c>"7"</c> match, and anything else by its trimmed text. Check on data counts matches with it and a joined table
/// follows links with it, so both find the same.
/// </summary>
public static class OntologyLinkKey
{
    /// <summary>What a value is compared by.</summary>
    /// <param name="value">The cell.</param>
    /// <returns>The key; <see langword="null"/> for an empty cell, which matches nothing.</returns>
    public static string? Of(object? value) => value switch
    {
        null => null,
        decimal number => Text(number),
        double number => Text((decimal)number),
        long or int => Text(Convert.ToDecimal(value, CultureInfo.InvariantCulture)),
        string text when string.IsNullOrWhiteSpace(text) => null,
        string text when decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => Text(number),
        _ => Table.CellText(value).Trim(),
    };

    private static string Text(decimal number) => number.ToString("G29", CultureInfo.InvariantCulture);
}
