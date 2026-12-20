using System.Globalization;
using System.Text;

namespace NeuRail.Core.Services;

/// <summary>
/// Reads a workbook as cells (R3.5): every cell's cached value and number format, merged areas, Excel Tables and defined
/// names, so a widget can find header blocks and columns itself. Formula text is never read, only the value Excel saved;
/// a formula saved without one is marked <see cref="WorkbookCell.Uncached"/>. Implemented in Infrastructure (Open XML, CSV).
/// </summary>
public interface IWorkbookReader
{
    /// <summary>The file extensions it reads, lower case with the dot (<c>.xlsx</c>, <c>.xlsm</c>, <c>.csv</c>).</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Reads a workbook. Macros in an <c>.xlsm</c> are never run: the file is read as data.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="fileName">The file's name, for its type and messages.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workbook.</returns>
    /// <exception cref="Widgets.WidgetException">The file isn't a workbook it can read, or is larger than its limits.</exception>
    Task<Workbook> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken);
}

/// <summary>A workbook as cells.</summary>
/// <param name="FileName">The file's name.</param>
/// <param name="Sheets">The visible sheets in workbook order.</param>
/// <param name="Tables">The Excel Tables.</param>
/// <param name="Names">The defined names that point at one rectangular area.</param>
public sealed record Workbook(string FileName, IReadOnlyList<WorkbookSheet> Sheets, IReadOnlyList<WorkbookArea> Tables, IReadOnlyList<WorkbookArea> Names)
{
    /// <summary>The most cells a workbook may hold, all sheets together.</summary>
    public const int MaxCells = 2_000_000;

    /// <summary>A sheet by name, ignoring case.</summary>
    /// <param name="name">The sheet's name.</param>
    /// <returns>The sheet, or null.</returns>
    public WorkbookSheet? Sheet(string name) => Sheets.FirstOrDefault(sheet => string.Equals(sheet.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>An Excel Table or a defined name by name, ignoring case; Tables first.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The area, or null.</returns>
    public WorkbookArea? Area(string name) =>
        Tables.Concat(Names).FirstOrDefault(area => string.Equals(area.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>A sheet's cells.</summary>
/// <param name="Name">The sheet's name.</param>
/// <param name="Cells">The non-empty cells, row by row.</param>
/// <param name="Merged">The merged areas.</param>
public sealed record WorkbookSheet(string Name, IReadOnlyList<WorkbookCell> Cells, IReadOnlyList<CellArea> Merged)
{
    private Dictionary<(int, int), WorkbookCell>? _byPosition;

    /// <summary>The number of rows down to the last non-empty cell.</summary>
    public int RowCount => Cells.Count == 0 ? 0 : Cells.Max(cell => cell.Row) + 1;

    /// <summary>The number of columns across to the last non-empty cell.</summary>
    public int ColumnCount => Cells.Count == 0 ? 0 : Cells.Max(cell => cell.Column) + 1;

    /// <summary>The cell at a position, or null when it is empty.</summary>
    /// <param name="row">The 0-based row.</param>
    /// <param name="column">The 0-based column.</param>
    /// <returns>The cell.</returns>
    public WorkbookCell? At(int row, int column)
    {
        _byPosition ??= Cells.GroupBy(cell => (cell.Row, cell.Column)).ToDictionary(group => group.Key, group => group.First());
        return _byPosition.GetValueOrDefault((row, column));
    }
}

/// <summary>One cell.</summary>
/// <param name="Row">The 0-based row.</param>
/// <param name="Column">The 0-based column.</param>
/// <param name="Value">The cached value: a <see cref="string"/>, <see cref="decimal"/>, <see cref="bool"/>, <see cref="DateTimeOffset"/>, or null.</param>
/// <param name="Format">The number format code (<c>0%</c>, <c>$#,##0</c>, <c>yyyy-mm-dd</c>), or null for General.</param>
public sealed record WorkbookCell(int Row, int Column, object? Value, string? Format = null)
{
    /// <summary>Whether the cell holds a formula.</summary>
    public bool Formula { get; init; }

    /// <summary>Whether it is a formula saved without a calculated value (often a link to another workbook).</summary>
    public bool Uncached => Formula && Value is null;

    /// <summary>The cell's address, such as <c>F12</c>.</summary>
    public string Reference => CellArea.Reference(Row, Column);
}

/// <summary>A rectangle of cells, 0-based and inclusive.</summary>
/// <param name="Top">The first row.</param>
/// <param name="Left">The first column.</param>
/// <param name="Bottom">The last row.</param>
/// <param name="Right">The last column.</param>
public readonly record struct CellArea(int Top, int Left, int Bottom, int Right)
{
    /// <summary>Whether a cell is inside.</summary>
    /// <param name="row">The 0-based row.</param>
    /// <param name="column">The 0-based column.</param>
    /// <returns>Whether it is inside.</returns>
    public bool Contains(int row, int column) => row >= Top && row <= Bottom && column >= Left && column <= Right;

    /// <summary>An address such as <c>F12</c> from a 0-based row and column.</summary>
    /// <param name="row">The 0-based row.</param>
    /// <param name="column">The 0-based column.</param>
    /// <returns>The address.</returns>
    public static string Reference(int row, int column)
    {
        var letters = new StringBuilder();
        for (var n = column + 1; n > 0; n = (n - 1) / 26)
        {
            letters.Insert(0, (char)('A' + ((n - 1) % 26)));
        }

        return letters.Append((row + 1).ToString(CultureInfo.InvariantCulture)).ToString();
    }

    /// <summary>Reads <c>A1:C10</c>, <c>$A$1:$C$10</c> or one cell <c>B2</c>.</summary>
    /// <param name="text">The reference.</param>
    /// <param name="area">The area, when it reads.</param>
    /// <returns>Whether it reads.</returns>
    public static bool TryParse(string? text, out CellArea area)
    {
        area = default;
        var parts = (text ?? string.Empty).Replace("$", string.Empty, StringComparison.Ordinal).Split(':');
        if (parts.Length is 0 or > 2 || !TryCell(parts[0], out var first))
        {
            return false;
        }

        var last = first;
        if (parts.Length == 2 && !TryCell(parts[1], out last))
        {
            return false;
        }

        area = new CellArea(Math.Min(first.Row, last.Row), Math.Min(first.Column, last.Column), Math.Max(first.Row, last.Row), Math.Max(first.Column, last.Column));
        return true;
    }

    private static bool TryCell(string text, out (int Row, int Column) cell)
    {
        cell = default;
        var letters = 0;
        var column = 0;
        while (letters < text.Length && char.IsAsciiLetter(text[letters]))
        {
            column = (column * 26) + (char.ToUpperInvariant(text[letters]) - 'A' + 1);
            letters++;
        }

        if (letters is 0 or > 3 || !int.TryParse(text.AsSpan(letters), NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row < 1 || row > 1_048_576)
        {
            return false;
        }

        cell = (row - 1, column - 1);
        return true;
    }
}

/// <summary>A named area: an Excel Table or a defined name.</summary>
/// <param name="Name">The name.</param>
/// <param name="Sheet">The sheet it is on.</param>
/// <param name="Area">Its cells; for an Excel Table, the first row is its header.</param>
public sealed record WorkbookArea(string Name, string Sheet, CellArea Area);
