using System.Globalization;
using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>A column of a sheet read as a table.</summary>
/// <param name="Name">The flattened header (<c>Revenue › Actual</c>).</param>
/// <param name="Type">The values' type.</param>
/// <param name="Format">The first number format of its values, or null.</param>
/// <param name="SheetColumn">The 0-based sheet column.</param>
internal sealed record SourceColumn(string Name, ColumnType Type, string? Format, int SheetColumn)
{
    /// <summary>Whether it is a rate, percentage or average, which is never summed.</summary>
    public bool IsRate => Format?.Contains('%', StringComparison.Ordinal) == true || Rate().IsMatch(Name);

    private static Regex Rate() => SourceTable.RatePattern();
}

/// <summary>
/// A sheet (or an Excel Table or named range) read as a table (spec "Reading workbooks"): the header block found, merged
/// parents carried across their span and joined with <c>›</c>, a leading title row skipped, Total rows left out, the
/// table ended at the first blank row, types and formats taken from the cells.
/// </summary>
/// <param name="Sheet">The sheet's name.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The data rows, one value per column.</param>
/// <param name="Totals">Rows left out as totals: 1-based row number and label.</param>
/// <param name="Uncached">Formula cells without a saved value, with their column index (at most 50).</param>
internal sealed partial record SourceTable(
    string Sheet, IReadOnlyList<SourceColumn> Columns, IReadOnlyList<object?[]> Rows, IReadOnlyList<(int Row, string Label)> Totals, IReadOnlyList<(int Column, WorkbookCell Cell)> Uncached)
{
    /// <summary>The most header rows a block has.</summary>
    public const int MaxHeaderRows = 3;

    public IReadOnlyList<string> Headers => [.. Columns.Select(column => column.Name)];

    public static SourceTable Read(WorkbookSheet sheet, CellArea? area)
    {
        var bounds = area ?? new CellArea(0, 0, Math.Max(0, sheet.RowCount - 1), Math.Max(0, sheet.ColumnCount - 1));
        var occupied = sheet.Cells.Where(cell => bounds.Contains(cell.Row, cell.Column)).Select(cell => cell.Row).Distinct().Order().ToList();
        if (occupied.Count == 0)
        {
            return new SourceTable(sheet.Name, [], [], [], []);
        }

        var top = occupied[0];
        if (area is null)
        {
            // A title row stands alone above a blank row: skip it.
            for (var i = 0; i + 1 < occupied.Count && Filled(sheet, occupied[i], bounds) == 1 && occupied[i + 1] > occupied[i] + 1; i++)
            {
                top = occupied[i + 1];
            }
        }

        var bottomHeader = top;
        while (bottomHeader - top + 1 < MaxHeaderRows && bottomHeader < bounds.Bottom && MergedDownOrAcross(sheet, bottomHeader, bounds))
        {
            bottomHeader++;
        }

        var columns = new List<(string Name, int Column)>();
        for (var column = bounds.Left; column <= bounds.Right; column++)
        {
            var parts = new List<string>();
            for (var row = top; row <= bottomHeader; row++)
            {
                if (HeaderText(sheet, row, column) is { Length: > 0 } text && (parts.Count == 0 || !string.Equals(parts[^1], text, StringComparison.OrdinalIgnoreCase)))
                {
                    parts.Add(text);
                }
            }

            var hasData = sheet.Cells.Any(cell => cell.Column == column && cell.Row > bottomHeader && cell.Row <= bounds.Bottom);
            if (parts.Count > 0 || hasData)
            {
                var name = parts.Count > 0 ? string.Join(DataRef.Separator, parts) : "Column " + CellArea.Reference(0, column)[..^1];
                columns.Add((Unique(Trim(name), columns.Select(known => known.Name)), column));
            }
        }

        var rows = new List<object?[]>();
        var totals = new List<(int, string)>();
        var uncached = new List<(int, WorkbookCell)>();
        for (var row = bottomHeader + 1; row <= bounds.Bottom; row++)
        {
            var values = new object?[columns.Count];
            var any = false;
            for (var c = 0; c < columns.Count; c++)
            {
                if (sheet.At(row, columns[c].Column) is { } cell)
                {
                    any = true;
                    values[c] = cell.Value;
                    if (cell.Uncached && uncached.Count < 50)
                    {
                        uncached.Add((c, cell));
                    }
                }
            }

            if (!any)
            {
                break;
            }

            if (values.Take(3).OfType<string>().FirstOrDefault(text => TotalPattern().IsMatch(text)) is { } label)
            {
                totals.Add((row + 1, label.Trim()));
                continue;
            }

            rows.Add(values);
        }

        var typed = new List<SourceColumn>(columns.Count);
        for (var c = 0; c < columns.Count; c++)
        {
            var type = TypeOf(rows.Select(row => row[c]).Where(value => value is not null).ToList());
            if (type == ColumnType.Text)
            {
                foreach (var row in rows)
                {
                    row[c] = AsText(row[c]);
                }
            }

            var format = sheet.Cells.FirstOrDefault(cell => cell.Column == columns[c].Column && cell.Row > bottomHeader && cell.Format is not null && cell.Value is not string)?.Format;
            typed.Add(new SourceColumn(columns[c].Name, type, format, columns[c].Column));
        }

        return new SourceTable(sheet.Name, typed, rows, totals, uncached);
    }

    /// <summary>A text form of a value for a text column or a join key.</summary>
    public static string? AsText(object? value) => value switch
    {
        null => null,
        string text => text,
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool yes => yes ? "Yes" : "No",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private static ColumnType TypeOf(List<object?> values)
    {
        if (values.Count == 0)
        {
            return ColumnType.Text;
        }

        return values.All(value => value is decimal) ? ColumnType.Number
            : values.All(value => value is DateTimeOffset) ? ColumnType.Date
            : values.All(value => value is bool) ? ColumnType.YesNo
            : ColumnType.Text;
    }

    // The header text at a cell, spaces collapsed: the cell's own text, or the text of the merged area it sits in.
    private static string? HeaderText(WorkbookSheet sheet, int row, int column)
    {
        var value = sheet.At(row, column) is { Value: not null } cell ? cell.Value
            : sheet.Merged.FirstOrDefault(area => area.Contains(row, column)) is { } merged && merged != default ? sheet.At(merged.Top, merged.Left)?.Value
            : null;
        return AsText(value) is { } text ? string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : null;
    }

    // Whether the header row has a merged area that spans columns or reaches the next row: then the next row is header too.
    private static bool MergedDownOrAcross(WorkbookSheet sheet, int row, CellArea bounds) =>
        sheet.Merged.Any(area => area.Top <= row && area.Bottom >= row && area.Right >= bounds.Left && area.Left <= bounds.Right
            && (area.Right > area.Left || area.Bottom > row)
            && sheet.At(area.Top, area.Left) is { Value: string });

    private static int Filled(WorkbookSheet sheet, int row, CellArea bounds) =>
        sheet.Cells.Count(cell => cell.Row == row && bounds.Contains(cell.Row, cell.Column));

    private static string Trim(string name) => name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength].TrimEnd() : name;

    private static string Unique(string name, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name;
        for (var n = 2; used.Contains(candidate); n++)
        {
            var suffix = $" ({n})";
            candidate = (name.Length + suffix.Length > TableLimits.MaxNameLength ? name[..(TableLimits.MaxNameLength - suffix.Length)] : name) + suffix;
        }

        return candidate;
    }

    [GeneratedRegex(@"^\s*(grand\s+total|sub-?\s?total|total)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TotalPattern();

    [GeneratedRegex(@"%|\b(rate|ratio|average|avg|mean|share)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex RatePattern();
}
