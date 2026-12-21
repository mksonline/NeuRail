using System.Text.RegularExpressions;

namespace NeuRail.Core.Data;

/// <summary>
/// The system's suggestions for sensitive data (spec §5.5b): names and sample values that likely hold personal or
/// secret data. A flagged detail counts as <see cref="Sensitivity.Confidential"/> until a user lowers it. Shared by
/// discovery, the sample checker, Peek and the Data Map (rule of two).
/// </summary>
public static partial class SensitivityHints
{
    /// <summary>What a Confidential value shows as, everywhere it is displayed during a run.</summary>
    public const string Mask = "••••";

    // Matched anywhere in a name: long enough not to hit ordinary words.
    private static readonly string[] Contained =
        ["email", "e_mail", "phone", "mobile", "salary", "wage", "birth", "address", "password", "passwd", "token", "secret", "iban", "passport", "social_security", "tax_id", "credit"];

    // Matched only as a whole part of a name (cust_ssn, card_no), so "sinus" or "scorecard" aren't flagged.
    private static readonly string[] Parts = ["ssn", "sin", "dob", "card", "pin", "cvv", "pwd"];

    /// <summary>Whether a detail or column name suggests sensitive data, such as <c>email</c>, <c>cust_ssn</c> or <c>BirthDate</c>.</summary>
    /// <param name="name">The name; <see langword="null"/> or empty is not sensitive.</param>
    /// <returns><see langword="true"/> when the name suggests it.</returns>
    public static bool IsSensitiveName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        // camelCase and PascalCase become snake_case, so "creditCard" and "credit_card" read the same.
        var snake = CaseBoundary().Replace(name.Trim(), "$1_$2").ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
        return Contained.Any(word => snake.Contains(word, StringComparison.Ordinal))
            || snake.Split('_', StringSplitOptions.RemoveEmptyEntries).Any(part => Parts.Contains(part, StringComparer.Ordinal));
    }

    /// <summary>
    /// Whether a sample value looks sensitive: an email address, a phone number, a card number that passes the Luhn
    /// check, or a US SSN or Canadian SIN shape.
    /// </summary>
    /// <param name="value">The value as text; <see langword="null"/> or empty is not sensitive.</param>
    /// <returns><see langword="true"/> when the value looks like one of them.</returns>
    public static bool IsSensitiveValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 200)
        {
            return false;
        }

        var text = value.Trim();
        if (Email().IsMatch(text) || GovernmentId().IsMatch(text))
        {
            return true;
        }

        var digits = new string([.. text.Where(char.IsAsciiDigit)]);
        var onlyNumberCharacters = text.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '+' or '(' or ')' or '.');
        if (!onlyNumberCharacters)
        {
            return false;
        }

        return (digits.Length is >= 13 and <= 19 && Luhn(digits))
            || (Phone().IsMatch(text) && digits.Length is >= 9 and <= 15);
    }

    /// <summary>The most values of a column <see cref="Suggest"/> looks at.</summary>
    public const int MaxSampleValues = 200;

    /// <summary>
    /// Whether a column's values suggest it is sensitive: at least three values, and more than half of them look like
    /// emails, phone or card numbers, or government ids (<see cref="IsSensitiveValue"/>).
    /// </summary>
    /// <param name="values">The column's values that aren't empty, as text.</param>
    /// <returns><see langword="true"/> when they suggest it.</returns>
    public static bool LookSensitive(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var total = 0;
        var sensitive = 0;
        foreach (var value in values)
        {
            total++;
            if (IsSensitiveValue(value))
            {
                sensitive++;
            }
        }

        return total >= 3 && sensitive * 2 > total;
    }

    /// <summary>
    /// The columns of a table that look sensitive with no one having said so (DEC-108): by name
    /// (<see cref="IsSensitiveName"/>), else by the values read (<see cref="LookSensitive"/>). It is the first stage
    /// of each Data Table's own ontology: an attached ontology's labels replace these suggestions.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <returns>The columns and why, in column order; empty when none looks sensitive.</returns>
    public static IReadOnlyList<SensitivityHint> Suggest(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var hints = new List<SensitivityHint>();
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var column = index;
            if (IsSensitiveName(table.Columns[column].Name))
            {
                hints.Add(new SensitivityHint(table.Columns[column].Name, SensitivityHintReason.Name));
            }
            else if (LookSensitive(table.Rows.Select(row => Table.CellText(row[column])).Where(text => text.Length > 0).Take(MaxSampleValues)))
            {
                hints.Add(new SensitivityHint(table.Columns[column].Name, SensitivityHintReason.Values));
            }
        }

        return hints;
    }

    /// <summary>The stricter of two labels: the effective label of a detail under a source's floor.</summary>
    /// <param name="first">One label.</param>
    /// <param name="second">The other.</param>
    /// <returns>The stricter one.</returns>
    public static Sensitivity Stricter(Sensitivity first, Sensitivity second) => first >= second ? first : second;

    /// <summary>A cell as it may be shown: <see cref="Mask"/> for a value of a Confidential column, else its text (redaction at the source).</summary>
    /// <param name="column">The cell's column.</param>
    /// <param name="cell">The cell.</param>
    /// <returns>The text; empty for an empty cell.</returns>
    public static string CellText(TableColumn column, object? cell)
    {
        ArgumentNullException.ThrowIfNull(column);
        var text = Table.CellText(cell);
        return column.Sensitivity == Sensitivity.Confidential && text.Length > 0 ? Mask : text;
    }

    private static bool Luhn(string digits)
    {
        var sum = 0;
        for (var index = 0; index < digits.Length; index++)
        {
            var digit = digits[digits.Length - 1 - index] - '0';
            if (index % 2 == 1)
            {
                digit = digit * 2 > 9 ? (digit * 2) - 9 : digit * 2;
            }

            sum += digit;
        }

        return sum % 10 == 0;
    }

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex CaseBoundary();

    [GeneratedRegex(@"^[^@\s]{1,64}@[^@\s]{1,255}\.[A-Za-z]{2,}$")]
    private static partial Regex Email();

    [GeneratedRegex(@"^(\d{3}-\d{2}-\d{4}|\d{3}[- ]\d{3}[- ]\d{3})$")]
    private static partial Regex GovernmentId();

    // A phone number written with a + or separators: "+1 416 555 0100", "(416) 555-0100", "416-555-0100".
    [GeneratedRegex(@"^(\+\d|\(\d{2,4}\)|\d{2,4}[ .-])[\d ().-]{6,}$")]
    private static partial Regex Phone();
}
