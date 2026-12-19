using System.Globalization;
using System.Text.Json;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Data;

/// <summary>
/// Reads and checks a model's JSON for Extract (R2.11): <c>{"rows":[{"field":{"value":…,"line":n}}]}</c>. A value must
/// have its field's type and cite a line of the document; a number or a date must appear on the line it cites (text may
/// paraphrase, so it isn't checked against the line). A value that breaks
/// a rule is left empty and the problem is listed, so the model can be asked again with the problems.
/// </summary>
internal static partial class ExtractReply
{
    /// <summary>The most problems listed for a retry.</summary>
    public const int MaxProblems = 20;

    /// <summary>The longest reply read, in characters; a longer one counts as unreadable.</summary>
    public const int MaxReplyLength = 1_000_000;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Reads a reply.</summary>
    /// <param name="reply">The model's text; a Markdown code fence around the JSON is allowed.</param>
    /// <param name="fields">The fields asked for.</param>
    /// <param name="lines">The document's lines, the first being line 1.</param>
    /// <param name="maxRows">The most rows wanted: 1 for one row per document.</param>
    /// <returns>The rows found and the problems; <see cref="Result.Readable"/> is <see langword="false"/> when the reply isn't the JSON asked for at all.</returns>
    public static Result Parse(string reply, IReadOnlyList<ExtractField> fields, IReadOnlyList<string> lines, int maxRows)
    {
        var problems = new List<string>();
        if (reply.Length > MaxReplyLength)
        {
            return new Result([], [$"The reply is longer than {MaxReplyLength} characters. Answer with the JSON object only."], Readable: false);
        }

        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(Unfence(reply), Options);
        }
        catch (JsonException)
        {
            return new Result([], ["The reply isn't JSON. Answer with the JSON object only."], Readable: false);
        }

        using (json)
        {
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("rows", out var rows)
                || rows.ValueKind != JsonValueKind.Array)
            {
                return new Result([], ["The JSON needs a \"rows\" array: {\"rows\": [ … ]}."], Readable: false);
            }

            if (rows.GetArrayLength() > maxRows)
            {
                problems.Add(maxRows == 1 ? "Give exactly one row for the document." : $"Give at most {maxRows} rows.");
            }

            var found = new List<Row>();
            var number = 0;
            foreach (var row in rows.EnumerateArray().Take(maxRows))
            {
                number++;
                if (row.ValueKind != JsonValueKind.Object)
                {
                    problems.Add($"Row {number} isn't an object.");
                    continue;
                }

                found.Add(ReadRow(row, number, fields, lines, problems));
            }

            return new Result(found, [.. problems.Take(MaxProblems)], Readable: true);
        }
    }

    private static Row ReadRow(JsonElement row, int number, IReadOnlyList<ExtractField> fields, IReadOnlyList<string> lines, List<string> problems)
    {
        var values = new object?[fields.Count];
        var cited = new int?[fields.Count];
        foreach (var property in row.EnumerateObject())
        {
            var index = IndexOf(fields, property.Name);
            if (index < 0)
            {
                problems.Add($"Row {number} has \"{(property.Name.Length > 40 ? property.Name[..40] + "…" : property.Name)}\", which isn't one of the fields.");
                continue;
            }

            var field = fields[index];
            var cell = property.Value;
            if (cell.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (cell.ValueKind != JsonValueKind.Object || !cell.TryGetProperty("value", out var value))
            {
                problems.Add($"Row {number}, \"{field.Name}\": give {{\"value\": …, \"line\": n}}, or null.");
                continue;
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (!cell.TryGetProperty("line", out var lineElement) || !lineElement.TryGetInt32(out var line) || line < 1 || line > lines.Count)
            {
                problems.Add($"Row {number}, \"{field.Name}\": \"line\" must be the number of the line the value is on, from 1 to {lines.Count}.");
                continue;
            }

            if (Read(value, field.Type) is not { } typed)
            {
                problems.Add($"Row {number}, \"{field.Name}\": the value must be {Expected(field.Type)}, or null when the document doesn't say.");
                continue;
            }

            if (typed is decimal amount && !OnLine(amount, lines[line - 1]))
            {
                problems.Add($"Row {number}, \"{field.Name}\": {amount.ToString(CultureInfo.InvariantCulture)} isn't on line {line}. Give the line it is on, or null.");
                continue;
            }

            if (typed is DateTimeOffset day && !DateOnLine(day, lines[line - 1]))
            {
                problems.Add($"Row {number}, \"{field.Name}\": {day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} isn't written on line {line}. Give the line the date is on, or null.");
                continue;
            }

            values[index] = typed;
            cited[index] = line;
        }

        return new Row(values, cited);
    }

    // A text cell is trimmed and cut to the table's limit; an empty one is no value.
    private static object? Read(JsonElement value, ColumnType type) => type switch
    {
        ColumnType.Text when value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text =>
            text.Length > TableLimits.MaxCellLength ? text[..TableLimits.MaxCellLength] : text,
        ColumnType.Number when value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) => number,
        ColumnType.Number when value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) => number,
        ColumnType.Date when value.ValueKind == JsonValueKind.String
            && DateTime.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) =>
            new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.Zero),
        ColumnType.YesNo when value.ValueKind is JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
        _ => null,
    };

    /// <summary>
    /// Whether a number is written on a line: its digits, without the sign, separators and trailing decimal zeros, are a
    /// run of the line's digits. <c>12000</c> is on "CAD 12,000.00"; <c>13000</c> isn't. This keeps the model from
    /// handing in a number it worked out instead of one the document states.
    /// </summary>
    /// <param name="number">The number.</param>
    /// <param name="line">The line's text.</param>
    /// <returns><see langword="true"/> when the line has it.</returns>
    internal static bool OnLine(decimal number, string line)
    {
        var text = Math.Abs(number).ToString(CultureInfo.InvariantCulture);
        text = text.Contains('.', StringComparison.Ordinal) ? text.TrimEnd('0').TrimEnd('.') : text;
        var digits = new string([.. text.Where(char.IsAsciiDigit)]);
        var lineDigits = new string([.. line.Where(c => char.IsAsciiDigit(c))]);
        return digits.Length > 0 && lineDigits.Contains(digits, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether a date is written on a line in any common form that names the same day: <c>2026-03-01</c>,
    /// <c>2026/03/01</c>, <c>01/03/2026</c> or <c>03/01/2026</c> (either order counts), <c>01.03.2026</c>, <c>1 March 2026</c>,
    /// <c>March 1, 2026</c>, <c>1-Mar-26</c>. Like <see cref="OnLine"/>, this keeps the model from handing in a date it
    /// worked out instead of one the document states.
    /// </summary>
    /// <param name="date">The date.</param>
    /// <param name="line">The line's text.</param>
    /// <returns><see langword="true"/> when the line names that day.</returns>
    internal static bool DateOnLine(DateTimeOffset date, string line)
    {
        foreach (System.Text.RegularExpressions.Match match in NumericDate().Matches(line))
        {
            var (a, b, c) = (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
            var days = match.Groups[1].Value.Length == 4
                ? [(a, b, c)]
                : new[] { (Year(c), b, a), (Year(c), a, b) };
            if (days.Any(day => Same(date, day.Item1, day.Item2, day.Item3)))
            {
                return true;
            }
        }

        foreach (System.Text.RegularExpressions.Match match in DayMonthYear().Matches(line))
        {
            if (Month(match.Groups[2].Value) is { } month
                && Same(date, Year(int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)), month, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)))
            {
                return true;
            }
        }

        foreach (System.Text.RegularExpressions.Match match in MonthDayYear().Matches(line))
        {
            if (Month(match.Groups[1].Value) is { } month
                && Same(date, Year(int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)), month, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)))
            {
                return true;
            }
        }

        return false;

        static int Year(int year) => year < 100 ? 2000 + year : year;

        static bool Same(DateTimeOffset date, int year, int month, int day) => date.Year == year && date.Month == month && date.Day == day;

        static int? Month(string name)
        {
            var key = name.TrimEnd('.').ToLowerInvariant();
            for (var i = 0; i < 12; i++)
            {
                var full = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[i].ToLowerInvariant();
                if (key == full || (key.Length >= 3 && full.StartsWith(key, StringComparison.Ordinal)))
                {
                    return i + 1;
                }
            }

            return null;
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\d)(\d{4}|\d{1,2})[-/.](\d{1,2})[-/.](\d{4}|\d{2})(?!\d)")]
    private static partial System.Text.RegularExpressions.Regex NumericDate();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!\d)(\d{1,2})(?:st|nd|rd|th)?[\s\-]+([A-Za-z]{3,9}\.?)[\s\-,]+(\d{4}|\d{2})(?!\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex DayMonthYear();

    [System.Text.RegularExpressions.GeneratedRegex(@"\b([A-Za-z]{3,9}\.?)\s+(\d{1,2})(?:st|nd|rd|th)?,?\s+(\d{4})(?!\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex MonthDayYear();

    private static int IndexOf(IReadOnlyList<ExtractField> fields, string name)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (string.Equals(fields[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string Expected(ColumnType type) => type switch
    {
        ColumnType.Number => "a JSON number as the document writes it, without currency or thousands separators",
        ColumnType.Date => "a date written yyyy-MM-dd",
        ColumnType.YesNo => "true or false",
        _ => "text",
    };

    // ```json … ``` around the object is common; anything else is left to the parser.
    private static string Unfence(string reply)
    {
        var text = reply.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var start = text.IndexOf('\n', StringComparison.Ordinal);
        var end = text.LastIndexOf("```", StringComparison.Ordinal);
        return start > 0 && end > start ? text[(start + 1)..end] : text;
    }

    /// <summary>A row the model gave: a value per field (or <see langword="null"/>), and the line each value cites.</summary>
    /// <param name="Values">The values, in the order of the fields.</param>
    /// <param name="Lines">The cited line of each value, from 1.</param>
    public sealed record Row(IReadOnlyList<object?> Values, IReadOnlyList<int?> Lines);

    /// <summary>What a reply held.</summary>
    /// <param name="Rows">The rows, with broken values left empty.</param>
    /// <param name="Problems">What was wrong, for a retry; empty when the reply was right.</param>
    /// <param name="Readable">Whether the reply was the JSON object asked for.</param>
    public sealed record Result(IReadOnlyList<Row> Rows, IReadOnlyList<string> Problems, bool Readable);
}
