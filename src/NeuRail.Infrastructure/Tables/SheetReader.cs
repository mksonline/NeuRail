using System.Globalization;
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

    // The most of a text that is ever looked at: one more than a cell keeps, so TableBuilder still marks it as cut.
    private const int MaxText = TableLimits.MaxCellLength + 1;

    // The unread cells named in the warning.
    private const int MaxUnread = 5;

    private readonly List<string> _strings;
    private readonly List<string?> _formats;
    private readonly bool _from1904;

    /// <summary>Creates a reader for a workbook's sheets.</summary>
    /// <param name="workbook">The workbook, which holds the texts and number formats its sheets share.</param>
    /// <param name="cancellationToken">Cancels reading them.</param>
    public SheetReader(WorkbookPart workbook, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        _strings = XlsxCells.Strings(workbook, cancellationToken, MaxText);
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
        var read = new Rows(maxRows);
        var (merged, isShared) = (false, false);
        using var reader = OpenXmlReader.Create(sheet);

        // Every element is one step, so a row of a million cells stops as soon as a million rows do. A row past the cap is
        // passed over, not kept, because the merged areas come after the rows.
        while ((check || !read.Truncated) && reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!reader.IsStartElement)
            {
                continue;
            }

            if (reader.ElementType == typeof(Row))
            {
                read.Start(reader.Attributes.FirstOrDefault(attribute => attribute.LocalName == "r").Value);
            }
            else if (reader.ElementType == typeof(Cell) && !read.Truncated)
            {
                Add(read, (Cell)reader.LoadCurrentElement()!);
            }
            else if (reader.ElementType == typeof(Cell))
            {
                // Past the cap a cell isn't kept: only whether it holds something is looked at, so that the rows left
                // out can be counted (R9.3). Its value comes by as the next element.
                isShared = reader.Attributes.FirstOrDefault(attribute => attribute.LocalName == "t").Value == "s";
            }
            else if (read.Truncated && (reader.ElementType == typeof(CellValue) || reader.ElementType == typeof(InlineString)))
            {
                var text = reader.LoadCurrentElement()!.InnerText;
                text = !isShared ? text : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < _strings.Count ? _strings[index] : string.Empty;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    read.Pass();
                }
            }
            else if (reader.ElementType == typeof(MergeCell))
            {
                merged |= CellArea.TryParse(((MergeCell)reader.LoadCurrentElement()!).Reference?.Value, out var area) && area.Top == 0;
            }
        }

        read.End();
        return read.Header is { } header ? File(read, header, merged) : null;

        TableFile File(Rows rows, string?[] header, bool merged)
        {
            // A column with neither a name nor a value is a gap between columns, not a column.
            var kept = Enumerable.Range(0, header.Length).Where(column => header[column] is not null || rows.Filled[column]).ToList();
            return new TableFile(SheetPath.Join(path, name), name, [.. kept.Select(column => header[column])], [.. rows.Kept.Select(row => kept.Select(column => row[column]).ToArray())])
            {
                Hints = [.. kept.Select(column => rows.Codes[column] ? ColumnType.Text : (ColumnType?)null)],
                Truncated = rows.Truncated,

                // Counted only by a read that went to the sheet's end.
                TotalRows = check && rows.Truncated ? rows.Kept.Count + rows.Passed : null,
                Problem = check ? Problem(path, TableFileReader.Shown(name), rows.HeaderRow, merged, kept.Where(column => header[column] is null).Select(column => CellArea.Reference(0, column)[..^1]).FirstOrDefault()) : null,
                Unread = rows.Unread,
                UnreadCount = rows.UnreadCount,
            };
        }
    }

    private static string? Problem(string path, string name, int headerRow, bool merged, string? unnamed) =>
        headerRow > 0 ? $"Row 1 of the sheet \"{name}\" of \"{path}\" is empty, so its columns have no names."
        : merged ? $"Row 1 of the sheet \"{name}\" of \"{path}\" has merged cells, so NeuRail can't tell its columns' names."
        : unnamed is not null ? $"Column {unnamed} of the sheet \"{name}\" of \"{path}\" has values but no name in row 1."
        : null;

    // Puts a cell in its column. A cell without a reference follows the one before it; one past the column limit is left out.
    private void Add(Rows rows, Cell cell)
    {
        var column = XlsxCells.ColumnIndex(cell.CellReference?.Value) ?? rows.Next;
        rows.Next = column + 1;
        if (column >= TableLimits.MaxColumns)
        {
            return;
        }

        var value = XlsxCells.Typed(cell, _strings, _formats);
        var unread = cell.DataType?.Value == CellValues.Error || (cell.CellFormula is not null && cell.CellValue is null);
        if (value is string text)
        {
            text = XlsxCells.Cut(text, MaxText);
            value = string.IsNullOrWhiteSpace(text) ? null : text;
        }
        else if (_from1904 && value is DateTimeOffset date)
        {
            unread = date > DateTimeOffset.MaxValue.AddDays(-Days1904);
            value = unread ? null : date.AddDays(Days1904);
        }

        if (value is null && !unread)
        {
            return;
        }

        // The first row that holds something names the columns, as text.
        rows.Put(column, value, unread, rows.Header is null && value is not null ? XlsxCells.Cut(XlsxCells.Text(cell, _strings, _formats), MaxText).Trim() : null);
    }

    // The rows read so far. The current row is kept, as the header or a row, when the next one starts.
    private sealed class Rows(int max)
    {
        private readonly List<int> _unread = [];
        private object?[]? _values;
        private string?[]? _names;
        private long _characters;
        private int _at = -1;
        private bool _isPassed;

        public string?[]? Header { get; private set; }

        public int HeaderRow { get; private set; }

        public List<object?[]> Kept { get; } = [];

        public bool[] Filled { get; } = new bool[TableLimits.MaxColumns];

        // Columns with text such as 00123: a code, not a number, which would lose its zeros.
        public bool[] Codes { get; } = new bool[TableLimits.MaxColumns];

        public List<string> Unread { get; } = [];

        public int UnreadCount { get; private set; }

        public bool Truncated { get; private set; }

        // The rows that hold a value and weren't kept: past the row cap or the character limit.
        public long Passed { get; private set; }

        public int Next { get; set; }

        public void Pass() => _isPassed = true;

        public void Start(string? reference)
        {
            End();
            _at = int.TryParse(reference, NumberStyles.None, CultureInfo.InvariantCulture, out var row) && row > 0 ? row - 1 : _at + 1;
            Next = 0;
        }

        public void Put(int column, object? value, bool unread, string? name)
        {
            _values ??= new object?[TableLimits.MaxColumns];
            _values[column] = value;
            if (unread)
            {
                _unread.Add(column);
            }

            if (Header is null)
            {
                _names ??= new string?[TableLimits.MaxColumns];
                _names[column] = string.IsNullOrEmpty(name) ? null : name;
            }
        }

        public void End()
        {
            Passed += _isPassed ? 1 : 0;
            _isPassed = false;
            if (_values is not { } values)
            {
                return;
            }

            _values = null;
            if (Header is null)
            {
                (Header, HeaderRow) = (_names, _at);
            }
            else if (Kept.Count == max)
            {
                Truncated = true;
                Passed++;
            }
            else
            {
                Keep(values);
            }

            _unread.Clear();
        }

        private void Keep(object?[] values)
        {
            Kept.Add(values);
            for (var column = 0; column < values.Length; column++)
            {
                Filled[column] |= values[column] is not null;
                Codes[column] |= values[column] is string text && text.Trim() is ['0', >= '0' and <= '9', ..];
                _characters += 1 + ((values[column] as string)?.Length ?? 0);
            }

            foreach (var column in _unread.Distinct().Order())
            {
                Filled[column] = true;
                if (++UnreadCount <= MaxUnread)
                {
                    Unread.Add(CellArea.Reference(_at, column));
                }
            }

            Truncated |= _characters >= ParserLimits.MaxCharacters;
        }
    }
}
