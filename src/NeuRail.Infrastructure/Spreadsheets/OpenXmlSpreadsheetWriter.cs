using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Table = NeuRail.Core.Data.Table;
using NeuRail.Core.Services;

namespace NeuRail.Infrastructure.Spreadsheets;

/// <summary>
/// Writes tables as an Excel workbook with the Open XML SDK (MIT, R2.14): one sheet per table, the column names in bold
/// in the first row, numbers and yes/no as typed cells, dates as dates, and text as inline strings, never as formulas.
/// </summary>
public sealed class OpenXmlSpreadsheetWriter : ISpreadsheetWriter
{
    /// <summary>The longest sheet name Excel allows.</summary>
    public const int MaxSheetName = 31;

    private const uint BoldStyle = 1;
    private const uint DateStyle = 2;

    /// <inheritdoc />
    public async Task WriteXlsxAsync(IReadOnlyList<Table> tables, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(output);
        if (tables.Count == 0)
        {
            throw new ArgumentException("A workbook needs at least one table.", nameof(tables));
        }

        // The package is built in memory: the SDK needs a seekable stream, and the output may not be one.
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var styles = workbook.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Stylesheet();
            var sheets = workbook.Workbook.AppendChild(new Sheets());
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint id = 1;
            foreach (var table in tables)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var worksheet = workbook.AddNewPart<WorksheetPart>();
                worksheet.Worksheet = new Worksheet(Sheet(table, cancellationToken));
                sheets.Append(new Sheet { Id = workbook.GetIdOfPart(worksheet), SheetId = id++, Name = SheetName(table.Name, names) });
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A sheet name Excel accepts, unique in the workbook: no <c>[ ] : * ? / \</c>, at most 31 characters.</summary>
    /// <param name="tableName">The table's name.</param>
    /// <param name="taken">The names used so far; the result is added.</param>
    /// <returns>The sheet name.</returns>
    internal static string SheetName(string tableName, HashSet<string> taken)
    {
        var clean = new string([.. tableName.Where(c => c is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\') && !char.IsControl(c))]).Trim('\'', ' ');
        clean = clean.Length == 0 ? "Sheet" : clean;
        var name = clean.Length > MaxSheetName ? clean[..MaxSheetName] : clean;
        for (var number = 2; !taken.Add(name); number++)
        {
            var suffix = $" ({number})";
            name = (clean.Length + suffix.Length > MaxSheetName ? clean[..(MaxSheetName - suffix.Length)] : clean) + suffix;
        }

        return name;
    }

    private static SheetData Sheet(Table table, CancellationToken cancellationToken)
    {
        var data = new SheetData();
        data.Append(new Row(table.Columns.Select(column => Text(column.Name, BoldStyle))));
        foreach (var row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            data.Append(new Row(row.Select(Cell)));
        }

        return data;
    }

    private static Cell Cell(object? value) => value switch
    {
        decimal number => new Cell { DataType = CellValues.Number, CellValue = new CellValue(number.ToString(CultureInfo.InvariantCulture)) },
        bool yes => new Cell { DataType = CellValues.Boolean, CellValue = new CellValue(yes ? "1" : "0") },
        // Excel's date numbers start in year 100; an earlier date is written as its text.
        DateTimeOffset date when date.UtcDateTime.Year < 100 => Text(date.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 0),
        DateTimeOffset date => new Cell
        {
            StyleIndex = DateStyle,
            CellValue = new CellValue(date.UtcDateTime.ToOADate().ToString(CultureInfo.InvariantCulture)),
        },
        string text => Text(text, 0),
        _ => new Cell(),
    };

    private static Cell Text(string text, uint style) => new()
    {
        DataType = CellValues.InlineString,
        StyleIndex = style == 0 ? null : style,
        InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(XmlSafe(text)) { Space = SpaceProcessingModeValues.Preserve }),
    };

    // Characters XML 1.0 can't hold are left out, so a stray control character can't make the workbook unreadable.
    private static string XmlSafe(string text) =>
        text.All(XmlConvertIsValid) ? text : new string([.. text.Where(XmlConvertIsValid)]);

    private static bool XmlConvertIsValid(char c) => c is '\t' or '\n' or '\r' || (c >= ' ' && c != '￾' && c != '￿');

    private static Stylesheet Stylesheet() => new(
        new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border()) { Count = 1 },
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true },
            new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true })
        { Count = 3 });
}
