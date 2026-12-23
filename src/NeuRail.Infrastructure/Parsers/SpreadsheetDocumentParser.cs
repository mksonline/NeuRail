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

    private static string Read(SpreadsheetDocument workbook, CancellationToken cancellationToken)
    {
        var text = new DocumentText(ParserLimits.MaxCharacters);
        var part = workbook.WorkbookPart;
        if (part?.Workbook?.Sheets is not { } sheets)
        {
            return string.Empty;
        }

        var strings = XlsxCells.Strings(part, cancellationToken);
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

    private static List<IReadOnlyList<string>> Rows(WorksheetPart worksheet, List<string> strings, List<string?> formats, CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<string>>();
        var characters = 0;
        using var reader = OpenXmlReader.Create(worksheet);
        while (reader.Read() && characters < ParserLimits.MaxCharacters)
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
