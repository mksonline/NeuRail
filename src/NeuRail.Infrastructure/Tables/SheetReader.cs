using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Parsers;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Reads one worksheet as a table, simply and strictly (DEC-129): row 1 names the columns, and a header it can't be sure
/// of is a <see cref="TableFile.Problem"/> rather than a guess. Rows are read one at a time and only saved values are
/// used: a formula is never worked out.
/// </summary>
internal sealed class SheetReader
{
    // Excel for Mac once counted days from 1904; the serials of such a workbook are this many days short.
    private const int Days1904 = 1462;

    // The unread cells named in the warning.
    private const int MaxUnread = 5;

    private readonly List<string> _strings;
    private readonly List<string?> _formats;
    private readonly bool _from1904;

    /// <summary>Creates a reader for a workbook's sheets.</summary>
    /// <param name="workbook">The workbook, which holds the texts and number formats its sheets share.</param>
    public SheetReader(WorkbookPart workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        _strings = XlsxCells.Strings(workbook);
        _formats = XlsxCells.Formats(workbook.WorkbookStylesPart?.Stylesheet);
        _from1904 = workbook.Workbook?.WorkbookProperties?.Date1904?.Value == true;
    }

    /// <summary>Reads a sheet.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="path">The workbook's path, for the key and the messages.</param>
    /// <param name="name">The sheet's name.</param>
    /// <param name="maxRows">The most rows under the header.</param>
    /// <param name="check">Whether to check the header, which reads the sheet to its end; a draft only samples it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The sheet; <see langword="null"/> when it holds nothing.</returns>
    public TableFile? Read(WorksheetPart sheet, string path, string name, int maxRows, bool check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        string?[]? header = null;
        var headerRow = 0;
        var rows = new List<object?[]>();
        var filled = new bool[TableLimits.MaxColumns];
        var codes = new bool[TableLimits.MaxColumns];
        var unread = new List<string>();
        int unreadCount = 0, characters = 0, at = -1;
        bool truncated = false, merged = false;
        using var reader = OpenXmlReader.Create(sheet);
        while ((check || !truncated) && reader.Read())
        {
            if (!reader.IsStartElement)
            {
                continue;
            }

            if (reader.ElementType == typeof(MergeCell))
            {
                merged |= CellArea.TryParse(((MergeCell)reader.LoadCurrentElement()!).Reference?.Value, out var area) && area.Top == 0;
                continue;
            }

            if (reader.ElementType != typeof(Row))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (truncated)
            {
                // The merged areas come after the rows, so the rest is passed over, not kept.
                continue;
            }

            var row = (Row)reader.LoadCurrentElement()!;
            at = row.RowIndex?.Value is { } index and > 0 ? (int)index - 1 : at + 1;
            var cells = Cells(row).ToList();
            if (!cells.Any(cell => cell.Value is not null || cell.Unread))
            {
                continue;
            }

            if (header is null)
            {
                header = new string?[TableLimits.MaxColumns];
                headerRow = at;
                foreach (var (column, cell, value, _) in cells)
                {
                    header[column] = value is null || XlsxCells.Text(cell, _strings, _formats).Trim() is not { Length: > 0 } text ? null : text;
                }

                continue;
            }

            if (rows.Count == maxRows)
            {
                truncated = true;
                continue;
            }

            var values = new object?[TableLimits.MaxColumns];
            foreach (var (column, _, value, isUnread) in cells)
            {
                values[column] = value;
                filled[column] |= value is not null || isUnread;
                codes[column] |= value is string text && IsCode(text);
                characters += 1 + ((value as string)?.Length ?? 0);
                if (isUnread && ++unreadCount <= MaxUnread)
                {
                    unread.Add(CellArea.Reference(at, column));
                }
            }

            rows.Add(values);
            truncated = characters >= ParserLimits.MaxCharacters;
        }

        if (header is null)
        {
            return null;
        }

        // A column with neither a name nor a value is a gap between columns, not a column.
        var kept = Enumerable.Range(0, header.Length).Where(column => header[column] is not null || filled[column]).ToList();
        return new TableFile(SheetPath.Join(path, name), name, [.. kept.Select(column => header[column])], [.. rows.Select(row => kept.Select(column => row[column]).ToArray())])
        {
            Hints = [.. kept.Select(column => codes[column] ? ColumnType.Text : (ColumnType?)null)],
            Truncated = truncated,
            Problem = check ? Problem(path, name, headerRow, merged, kept.Where(column => header[column] is null).Select(column => CellArea.Reference(0, column)[..^1]).FirstOrDefault()) : null,
            Unread = unread,
            UnreadCount = unreadCount,
        };
    }

    private static string? Problem(string path, string name, int headerRow, bool merged, string? unnamed) =>
        headerRow > 0 ? $"Row 1 of the sheet \"{name}\" of \"{path}\" is empty, so its columns have no names."
        : merged ? $"Row 1 of the sheet \"{name}\" of \"{path}\" has merged cells, so NeuRail can't tell its columns' names."
        : unnamed is not null ? $"Column {unnamed} of the sheet \"{name}\" of \"{path}\" has values but no name in row 1."
        : null;

    // The row's cells inside the column limit. A cell without a reference follows the one before it.
    private IEnumerable<(int Column, Cell Cell, object? Value, bool Unread)> Cells(Row row)
    {
        var next = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            var column = XlsxCells.ColumnIndex(cell.CellReference?.Value) ?? next;
            next = column + 1;
            if (column >= TableLimits.MaxColumns)
            {
                continue;
            }

            var value = XlsxCells.Typed(cell, _strings, _formats) is var typed && typed is string text && string.IsNullOrWhiteSpace(text) ? null : typed;
            var unread = cell.DataType?.Value == CellValues.Error || (cell.CellFormula is not null && cell.CellValue is null);
            if (_from1904 && value is DateTimeOffset date)
            {
                unread = date > DateTimeOffset.MaxValue.AddDays(-Days1904);
                value = unread ? null : date.AddDays(Days1904);
            }

            yield return (column, cell, value, unread);
        }
    }

    // Text such as 00123 is a code, not a number: reading it as one would lose its zeros.
    private static bool IsCode(string text) => text.Trim() is ['0', >= '0' and <= '9', ..];
}
