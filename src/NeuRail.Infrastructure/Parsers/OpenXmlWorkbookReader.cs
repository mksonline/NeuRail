using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Workbook = NeuRail.Core.Services.Workbook;

namespace NeuRail.Infrastructure.Parsers;

/// <summary>
/// Reads .xlsx and .xlsm workbooks with the Open XML SDK, and .csv files, as cells (R3.5): cached values with their
/// number formats, merged areas, Excel Tables and single-area defined names. Macros are never run; formula text is never
/// read. The package limits of <see cref="OfficePackage"/> apply, and at most <see cref="Workbook.MaxCells"/> cells.
/// </summary>
public sealed partial class OpenXmlWorkbookReader : IWorkbookReader
{
    /// <inheritdoc />
    public IReadOnlyList<string> Extensions { get; } = [".xlsx", ".xlsm", ".csv"];

    /// <inheritdoc />
    public async Task<Workbook> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(fileName);
        if (string.Equals(Path.GetExtension(fileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return await ReadCsvAsync(content, fileName, cancellationToken).ConfigureAwait(false);
        }

        return await OfficePackage.ReadAsync<SpreadsheetDocument, Workbook>(
            content, fileName, "Excel", stream => SpreadsheetDocument.Open(stream, false, OfficePackage.Settings), (document, token) => Read(document, fileName, token), cancellationToken).ConfigureAwait(false);
    }

    private static Workbook Read(SpreadsheetDocument document, string fileName, CancellationToken cancellationToken)
    {
        var part = document.WorkbookPart;
        if (part?.Workbook?.Sheets is not { } all)
        {
            return new Workbook(fileName, [], [], []);
        }

        var strings = XlsxCells.Strings(part, cancellationToken);
        var formats = XlsxCells.Formats(part.WorkbookStylesPart?.Stylesheet);
        var sheets = new List<WorkbookSheet>();
        var tables = new List<WorkbookArea>();
        var count = 0;
        foreach (var sheet in all.Elements<Sheet>())
        {
            if (sheet.State?.Value == SheetStateValues.Hidden || sheet.State?.Value == SheetStateValues.VeryHidden || sheet.Id?.Value is not { } id || part.GetPartById(id) is not WorksheetPart worksheet)
            {
                continue;
            }

            var name = sheet.Name?.Value ?? "Sheet";
            var cells = new List<WorkbookCell>();
            foreach (var row in worksheet.Worksheet?.Descendants<Row>() ?? [])
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rowIndex = row.RowIndex?.Value is { } r and > 0 ? (int)r - 1 : -1;
                var column = 0;
                foreach (var cell in row.Elements<Cell>())
                {
                    var at = XlsxCells.ColumnIndex(cell.CellReference?.Value) ?? column;
                    var rowOf = rowIndex >= 0 ? rowIndex : XlsxCells.RowIndex(cell.CellReference?.Value) ?? 0;
                    column = at + 1;
                    var formula = cell.CellFormula is not null;
                    var value = XlsxCells.Typed(cell, strings, formats);
                    if ((value is null && !formula) || at > 16_383)
                    {
                        continue;
                    }

                    if (++count > Workbook.MaxCells)
                    {
                        throw new WidgetException($"\"{fileName}\" has more than {Workbook.MaxCells:N0} cells.", "Keep only the sheets the slides use, or save the data as a smaller workbook.");
                    }

                    cells.Add(new WorkbookCell(rowOf, at, value, XlsxCells.FormatOf(cell, formats)) { Formula = formula });
                }
            }

            var merged = (worksheet.Worksheet?.Elements<MergeCells>() ?? []).SelectMany(group => group.Elements<MergeCell>())
                .Select(merge => CellArea.TryParse(merge.Reference?.Value, out var area) ? area : (CellArea?)null)
                .OfType<CellArea>().ToList();
            sheets.Add(new WorkbookSheet(name, cells, merged));
            foreach (var table in worksheet.TableDefinitionParts)
            {
                if (table.Table is { } definition && CellArea.TryParse(definition.Reference?.Value, out var area))
                {
                    tables.Add(new WorkbookArea(definition.DisplayName?.Value ?? definition.Name?.Value ?? "Table", name, area));
                }
            }
        }

        return new Workbook(fileName, sheets, tables, Names(part.Workbook.DefinedNames, sheets));
    }

    // Defined names that point at one area of a visible sheet: Budget!$A$1:$F$12 or 'Sales 2026'!$A$1:$B$5.
    private static List<WorkbookArea> Names(DefinedNames? names, List<WorkbookSheet> sheets)
    {
        var areas = new List<WorkbookArea>();
        foreach (var name in names?.Elements<DefinedName>() ?? [])
        {
            if (name.Name?.Value is not { Length: > 0 } label || label.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase) || name.Hidden?.Value == true)
            {
                continue;
            }

            if (NameTarget().Match(name.Text ?? string.Empty) is { Success: true } target && CellArea.TryParse(target.Groups["area"].Value, out var area))
            {
                var sheet = target.Groups["quoted"].Success ? target.Groups["quoted"].Value.Replace("''", "'", StringComparison.Ordinal) : target.Groups["plain"].Value;
                if (sheets.Any(known => string.Equals(known.Name, sheet, StringComparison.OrdinalIgnoreCase)))
                {
                    areas.Add(new WorkbookArea(label, sheet, area));
                }
            }
        }

        return areas;
    }

    private static async Task<Workbook> ReadCsvAsync(Stream content, string fileName, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[ParserLimits.MaxCharacters + 1];
        var read = 0;
        int chunk;
        while (read < buffer.Length && (chunk = await reader.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
        {
            read += chunk;
        }

        if (read > ParserLimits.MaxCharacters)
        {
            throw new WidgetException($"\"{fileName}\" has more than {ParserLimits.MaxCharacters:N0} characters.", "Save a smaller extract of the data.");
        }

        var raw = new string(buffer, 0, read);
        var rows = CsvDocumentParser.Parse(raw, CsvDocumentParser.DetectSeparator(raw), ParserLimits.MaxCharacters);
        var cells = new List<WorkbookCell>();
        for (var r = 0; r < rows.Count; r++)
        {
            for (var c = 0; c < rows[r].Count && c < 16_384; c++)
            {
                if (Csv(rows[r][c]) is ({ } value, var format))
                {
                    cells.Add(new WorkbookCell(r, c, value, format));
                }
            }
        }

        return new Workbook(fileName, [new WorkbookSheet(Path.GetFileNameWithoutExtension(fileName), cells, [])], [], []);
    }

    // A CSV cell has no format, so numbers, percentages and ISO dates are read from the text; the rest stays text.
    internal static (object? Value, string? Format) Csv(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return (null, null);
        }

        if (trimmed.EndsWith('%') && decimal.TryParse(trimmed[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var percent))
        {
            return (percent / 100m, "0%");
        }

        if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return (number, null);
        }

        if (trimmed.Length > 1 && trimmed[0] is '$' or '€' or '£' && decimal.TryParse(trimmed[1..], NumberStyles.Number, CultureInfo.InvariantCulture, out var money))
        {
            return (money, $"{trimmed[0]}#,##0");
        }

        if (DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date))
        {
            return (new DateTimeOffset(date, TimeSpan.Zero), "yyyy-mm-dd");
        }

        return (trimmed, null);
    }

    [GeneratedRegex(@"^(?:'(?<quoted>(?:[^']|'')+)'|(?<plain>[^'!:\s]+))!(?<area>\$?[A-Za-z]{1,3}\$?\d{1,7}(?::\$?[A-Za-z]{1,3}\$?\d{1,7})?)$", RegexOptions.CultureInvariant)]
    private static partial Regex NameTarget();
}
