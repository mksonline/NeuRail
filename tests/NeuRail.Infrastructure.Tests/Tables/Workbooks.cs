using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>Workbooks written cell by cell, so a test can hold what Excel saves and what a broken file holds.</summary>
internal static class Workbooks
{
    /// <summary>A workbook of the sheets; a name starting with <c>!</c> is hidden. Style 1 is a date.</summary>
    public static byte[] Create(params (string Name, string Rows)[] sheets) => Create(false, sheets);

    /// <summary>A workbook, counting days from 1904 or not.</summary>
    public static byte[] Create(bool from1904, params (string Name, string Rows)[] sheets)
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook(new WorkbookProperties { Date1904 = from1904 });
            workbook.AddNewPart<WorkbookStylesPart>().Stylesheet = new Stylesheet(new CellFormats(new CellFormat(), new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true }));
            var list = workbook.Workbook.AppendChild(new Sheets());
            foreach (var (name, rows) in sheets)
            {
                var part = workbook.AddNewPart<WorksheetPart>();
                var body = rows.Contains("<sheetData>", StringComparison.Ordinal) ? rows : $"<sheetData>{rows}</sheetData>";
                using var xml = new MemoryStream(Encoding.UTF8.GetBytes($"<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">{body}</worksheet>"));
                part.FeedData(xml);
                list.Append(new Sheet { Name = name.TrimStart('!'), SheetId = (uint)list.ChildElements.Count + 1, Id = workbook.GetIdOfPart(part), State = name[0] == '!' ? SheetStateValues.Hidden : null });
            }
        }

        return buffer.ToArray();
    }

    /// <summary>A row of cells from column A: text as text, anything else as a number; <see langword="null"/> leaves a gap.</summary>
    public static string Row(int row, params object?[] cells) =>
        $"<row r=\"{row}\">{string.Concat(cells.Select((cell, column) => cell is null ? string.Empty : Cell($"{(char)('A' + column)}{row}", cell)))}</row>";

    /// <summary>One cell.</summary>
    public static string Cell(string at, object value) => value is string text
        ? $"<c r=\"{at}\" t=\"str\"><v>{text}</v></c>"
        : FormattableString.Invariant($"<c r=\"{at}\"><v>{value}</v></c>");
}
