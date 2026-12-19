using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads Excel workbooks (<c>.xlsx</c>) with the Open XML SDK (MIT, R1.56): each sheet in workbook order as a heading
/// and a Markdown table of its cells, with shared and inline strings, booleans, and dates shown as dates. Rows are read
/// one at a time, so a large sheet doesn't load into memory at once.
/// </summary>
public sealed class SpreadsheetDocumentParser : IDocumentParser
{
    // Built-in number formats that show a date or time (ECMA-376 Part 1, §18.8.30).
    private static readonly HashSet<uint> DateFormats = [14, 15, 16, 17, 18, 19, 20, 21, 22, 45, 46, 47];

    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".xlsx"];

    /// <inheritdoc />
    public async Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        var text = await OfficePackage.ReadAsync(
            content, fileName, "Excel", stream => SpreadsheetDocument.Open(stream, false, OfficePackage.Settings), Read, cancellationToken).ConfigureAwait(false);
        return new Document(fileName, text);
    }

    /// <summary>Reads the first rows of every visible sheet, for the ontology introspector.</summary>
    /// <param name="content">The workbook.</param>
    /// <param name="fileName">Its name, for messages.</param>
    /// <param name="maxRows">The most rows to read from each sheet.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Each sheet's name and rows, in workbook order.</returns>
    internal static Task<List<(string Sheet, List<IReadOnlyList<string>> Rows)>> SheetsAsync(Stream content, string fileName, int maxRows, CancellationToken cancellationToken) =>
        OfficePackage.ReadAsync(content, fileName, "Excel", stream => SpreadsheetDocument.Open(stream, false, OfficePackage.Settings), (workbook, token) =>
        {
            var sheets = new List<(string, List<IReadOnlyList<string>>)>();
            var part = workbook.WorkbookPart;
            if (part?.Workbook?.Sheets is not { } all)
            {
                return sheets;
            }

            var strings = part.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(item => item.InnerText).ToList() ?? [];
            var dates = DateStyles(part.WorkbookStylesPart?.Stylesheet);
            foreach (var sheet in all.Elements<Sheet>())
            {
                if (sheet.State?.Value != SheetStateValues.Hidden && sheet.Id?.Value is { } id && part.GetPartById(id) is WorksheetPart worksheet)
                {
                    sheets.Add((sheet.Name?.Value ?? "Sheet", Rows(worksheet, strings, dates, token, maxRows)));
                }
            }

            return sheets;
        }, cancellationToken);

    private static string Read(SpreadsheetDocument workbook, CancellationToken cancellationToken)
    {
        var text = new DocumentText(ParserLimits.MaxCharacters);
        var part = workbook.WorkbookPart;
        if (part?.Workbook?.Sheets is not { } sheets)
        {
            return string.Empty;
        }

        var strings = part.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(item => item.InnerText).ToList() ?? [];
        var dates = DateStyles(part.WorkbookStylesPart?.Stylesheet);
        foreach (var sheet in sheets.Elements<Sheet>())
        {
            if (text.IsFull || sheet.Id?.Value is not { } id || part.GetPartById(id) is not WorksheetPart worksheet)
            {
                continue;
            }

            text.Paragraph().AppendLine($"## Sheet: {sheet.Name?.Value}{(sheet.State?.Value == SheetStateValues.Hidden ? " (hidden)" : string.Empty)}").Paragraph();
            MarkdownTable.Write(text, Rows(worksheet, strings, dates, cancellationToken));
        }

        return text.ToString();
    }

    private static List<IReadOnlyList<string>> Rows(WorksheetPart worksheet, List<string> strings, HashSet<uint> dates, CancellationToken cancellationToken, int maxRows = int.MaxValue)
    {
        var rows = new List<IReadOnlyList<string>>();
        var characters = 0;
        using var reader = OpenXmlReader.Create(worksheet);
        while (rows.Count < maxRows && reader.Read() && characters < ParserLimits.MaxCharacters)
        {
            if (reader.ElementType != typeof(Row) || !reader.IsStartElement)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var cells = new List<string>();
            foreach (var cell in ((Row)reader.LoadCurrentElement()!).Elements<Cell>())
            {
                var column = ColumnIndex(cell.CellReference?.Value) ?? cells.Count;
                if (column > 16_384)
                {
                    continue;
                }

                while (cells.Count < column)
                {
                    cells.Add(string.Empty);
                }

                var value = Value(cell, strings, dates);
                characters += value.Length + 1;
                cells.Add(value);
            }

            if (cells.Any(cell => cell.Length > 0))
            {
                rows.Add(cells);
            }
        }

        return rows;
    }

    private static string Value(Cell cell, List<string> strings, HashSet<uint> dates)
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

        if ((type is null || type == CellValues.Number) && cell.StyleIndex?.Value is { } style && dates.Contains(style)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > -657435 and < 2958466)
        {
            var date = DateTime.FromOADate(serial);
            return date.TimeOfDay == TimeSpan.Zero
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : date.ToString(serial < 1 ? "HH:mm:ss" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return raw;
    }

    // The cell styles (indexes into cellXfs) whose number format shows a date or time: a built-in date format, or a custom
    // format with a day, month or year code outside quotes and brackets.
    private static HashSet<uint> DateStyles(Stylesheet? stylesheet)
    {
        var custom = stylesheet?.NumberingFormats?.Elements<NumberingFormat>()
            .Where(format => format.NumberFormatId?.Value is not null && IsDateCode(format.FormatCode?.Value))
            .Select(format => format.NumberFormatId!.Value).ToHashSet() ?? [];
        var styles = new HashSet<uint>();
        var index = 0u;
        foreach (var format in stylesheet?.CellFormats?.Elements<CellFormat>() ?? [])
        {
            if (format.NumberFormatId?.Value is { } id && (DateFormats.Contains(id) || custom.Contains(id)))
            {
                styles.Add(index);
            }

            index++;
        }

        return styles;
    }

    internal static bool IsDateCode(string? code)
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

    // "BC12" → 54 (zero-based column); null for a missing or malformed reference.
    internal static int? ColumnIndex(string? reference)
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
}
