using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads XLSX cells the same way for the spreadsheet parser (text for documents) and the workbook reader (typed values
/// for Presentation): shared strings, inline strings, booleans, number formats and dates from the cell style. Only cached
/// values are read, never formula text.
/// </summary>
internal static class XlsxCells
{
    // Built-in number formats that show a date or time (ECMA-376 Part 1, §18.8.30).
    private static readonly HashSet<uint> DateFormats = [14, 15, 16, 17, 18, 19, 20, 21, 22, 45, 46, 47];

    // The codes of the built-in formats a workbook reader cares about: numbers, percentages, currency and dates.
    private static readonly Dictionary<uint, string> BuiltIn = new()
    {
        [1] = "0",
        [2] = "0.00",
        [3] = "#,##0",
        [4] = "#,##0.00",
        [5] = "$#,##0",
        [6] = "$#,##0",
        [7] = "$#,##0.00",
        [8] = "$#,##0.00",
        [9] = "0%",
        [10] = "0.00%",
        [11] = "0.00E+00",
        [14] = "m/d/yyyy",
        [15] = "d-mmm-yy",
        [16] = "d-mmm",
        [17] = "mmm-yy",
        [22] = "m/d/yyyy h:mm",
        [37] = "#,##0",
        [38] = "#,##0",
        [39] = "#,##0.00",
        [40] = "#,##0.00",
        [44] = "$#,##0.00",
    };

    /// <summary>The workbook's shared strings in order, read one at a time: a hostile file may hold millions.</summary>
    /// <param name="part">The workbook.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="maxLength">The longest text kept; a longer one is cut.</param>
    /// <returns>The texts.</returns>
    public static List<string> Strings(WorkbookPart part, CancellationToken cancellationToken, int maxLength = int.MaxValue)
    {
        var strings = new List<string>();
        if (part.SharedStringTablePart is not { } shared)
        {
            return strings;
        }

        using var reader = OpenXmlReader.Create(shared);
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.IsStartElement && reader.ElementType == typeof(SharedStringItem))
            {
                strings.Add(Cut(reader.LoadCurrentElement()!.InnerText, maxLength));
            }
        }

        return strings;
    }

    /// <summary>A text, at most <paramref name="maxLength"/> characters of it.</summary>
    public static string Cut(string text, int maxLength) => text.Length > maxLength ? text[..maxLength] : text;

    /// <summary>The number format code of each cell style (an index into cellXfs), null for General.</summary>
    public static List<string?> Formats(Stylesheet? stylesheet)
    {
        var custom = stylesheet?.NumberingFormats?.Elements<NumberingFormat>()
            .Where(format => format.NumberFormatId?.Value is not null && format.FormatCode?.Value is not null)
            .GroupBy(format => format.NumberFormatId!.Value)
            .ToDictionary(group => group.Key, group => group.First().FormatCode!.Value!) ?? [];
        var formats = new List<string?>();
        foreach (var format in stylesheet?.CellFormats?.Elements<CellFormat>() ?? [])
        {
            var id = format.NumberFormatId?.Value ?? 0;
            formats.Add(custom.TryGetValue(id, out var code) ? code : BuiltIn.TryGetValue(id, out var builtIn) ? builtIn : DateFormats.Contains(id) ? "m/d/yyyy" : null);
        }

        return formats;
    }

    /// <summary>The format code of a cell's style, or null.</summary>
    public static string? FormatOf(Cell cell, List<string?> formats) =>
        cell.StyleIndex?.Value is { } style && style < formats.Count ? formats[(int)style] : null;

    /// <summary>Whether a number format code shows a date: a day or year code outside quotes and brackets.</summary>
    public static bool IsDateCode(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        var outside = new System.Text.StringBuilder();
        var quoted = false;
        var bracketed = false;
        foreach (var character in code)
        {
            quoted = character == '"' ? !quoted : quoted;
            bracketed = character == '[' || (bracketed && character != ']');
            if (!quoted && !bracketed && character is not '"' and not ']')
            {
                outside.Append(char.ToLowerInvariant(character));
            }
        }

        var letters = outside.ToString();
        return letters.Contains('y', StringComparison.Ordinal) || letters.Contains('d', StringComparison.Ordinal);
    }

    /// <summary>"BC12" → 54 (zero-based column); null for a missing or malformed reference.</summary>
    public static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return null;
        }

        var column = 0;
        var letters = 0;
        foreach (var character in reference)
        {
            if (!char.IsAsciiLetter(character))
            {
                break;
            }

            column = (column * 26) + (char.ToUpperInvariant(character) - 'A' + 1);
            letters++;
            if (letters > 3)
            {
                return null;
            }
        }

        return letters == 0 ? null : column - 1;
    }

    /// <summary>"BC12" → 11 (zero-based row); null for a missing or malformed reference.</summary>
    public static int? RowIndex(string? reference)
    {
        var digits = (reference ?? string.Empty).SkipWhile(char.IsAsciiLetter).ToArray();
        return digits.Length is > 0 and <= 7 && digits.All(char.IsAsciiDigit) && int.Parse(digits, CultureInfo.InvariantCulture) is var row and > 0 ? row - 1 : null;
    }

    /// <summary>A cell as text: dates as ISO dates, booleans as TRUE or FALSE, numbers as saved.</summary>
    public static string Text(Cell cell, List<string> strings, List<string?> formats)
    {
        var raw = cell.CellValue?.Text ?? string.Empty;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < strings.Count ? strings[index] : string.Empty;
        }

        if (type == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText ?? string.Empty;
        }

        if (type == CellValues.Boolean)
        {
            return raw == "1" ? "TRUE" : "FALSE";
        }

        if ((type is null || type == CellValues.Number) && IsDateCode(FormatOf(cell, formats)) && Serial(raw) is { } date)
        {
            return date.TimeOfDay == TimeSpan.Zero
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : date.ToString(double.Parse(raw, CultureInfo.InvariantCulture) < 1 ? "HH:mm:ss" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return raw;
    }

    /// <summary>A cell's cached value as a table value: text, a decimal, a boolean, a date, or null (empty, error or no cached value).</summary>
    public static object? Typed(Cell cell, List<string> strings, List<string?> formats)
    {
        var type = cell.DataType?.Value;
        if (type == CellValues.Error || cell.CellValue is null && type != CellValues.InlineString)
        {
            return null;
        }

        if (type == CellValues.SharedString || type == CellValues.InlineString || type == CellValues.String)
        {
            var text = type == CellValues.String ? cell.CellValue!.Text : Text(cell, strings, formats);
            return text.Length == 0 ? null : text;
        }

        var raw = cell.CellValue!.Text;
        if (type == CellValues.Boolean)
        {
            return raw == "1";
        }

        if (IsDateCode(FormatOf(cell, formats)) && Serial(raw) is { } date)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc));
        }

        return decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : raw.Length == 0 ? null : raw;
    }

    private static DateTime? Serial(string raw) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > -657435 and < 2958466 ? DateTime.FromOADate(serial) : null;
}
