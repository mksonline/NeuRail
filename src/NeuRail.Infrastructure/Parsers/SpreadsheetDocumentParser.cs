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

            var strings = XlsxCells.Strings(part);
            var formats = XlsxCells.Formats(part.WorkbookStylesPart?.Stylesheet);
            foreach (var sheet in all.Elements<Sheet>())
            {
                if (sheet.State?.Value != SheetStateValues.Hidden && sheet.Id?.Value is { } id && part.GetPartById(id) is WorksheetPart worksheet)
                {
                    sheets.Add((sheet.Name?.Value ?? "Sheet", Rows(worksheet, strings, formats, token, maxRows)));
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

        var strings = XlsxCells.Strings(part);
        var formats = XlsxCells.Formats(part.WorkbookStylesPart?.Stylesheet);
        foreach (var sheet in sheets.Elements<Sheet>())
        {
            if (text.IsFull || sheet.Id?.Value is not { } id || part.GetPartById(id) is not WorksheetPart worksheet)
            {
                continue;
            }

            text.Paragraph().AppendLine($"## Sheet: {sheet.Name?.Value}{(sheet.State?.Value == SheetStateValues.Hidden ? " (hidden)" : string.Empty)}").Paragraph();
            MarkdownTable.Write(text, Rows(worksheet, strings, formats, cancellationToken));
        }

        return text.ToString();
    }

    private static List<IReadOnlyList<string>> Rows(WorksheetPart worksheet, List<string> strings, List<string?> formats, CancellationToken cancellationToken, int maxRows = int.MaxValue)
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
                var column = XlsxCells.ColumnIndex(cell.CellReference?.Value) ?? cells.Count;
                if (column > 16_384)
                {
                    continue;
                }

                while (cells.Count < column)
                {
                    cells.Add(string.Empty);
                }

                var value = XlsxCells.Text(cell, strings, formats);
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
}
