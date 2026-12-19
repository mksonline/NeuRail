using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Outputs;

/// <summary>Builds a <see cref="ChartSpec"/> from a table for Chart: picks the columns and the kind, and checks the limits.</summary>
internal static class ChartData
{
    /// <summary>The most slices a pie has; the rest are added up as "Other".</summary>
    public const int MaxSlices = ChartSpec.MaxSeries;

    /// <summary>Builds the spec.</summary>
    /// <param name="table">The table.</param>
    /// <param name="kind">The kind asked for; <see cref="ChartKind.Auto"/> picks one.</param>
    /// <param name="x">The x column's name; empty picks one.</param>
    /// <param name="values">The value columns' names; empty takes every number column.</param>
    /// <param name="title">The title, or empty for one made from the columns.</param>
    /// <returns>The spec.</returns>
    /// <exception cref="WidgetException">A column doesn't exist or has the wrong type, or the table is too big to draw.</exception>
    public static ChartSpec Build(Table table, ChartKind kind, string? x, IReadOnlyList<string> values, string title)
    {
        var xIndex = string.IsNullOrWhiteSpace(x) ? -1 : Find(table, x.Trim());
        var series = values.Count > 0 ? [.. values.Select(name => Find(table, name))] : new List<int>();
        if (xIndex < 0)
        {
            // A text or date column for the labels; for a scatter, or when there is none, a number column.
            // Confidential columns are never picked: their values can't be drawn (DEC-079).
            xIndex = kind == ChartKind.Scatter ? -1 : FirstIndex(table, column => column.Type is ColumnType.Text or ColumnType.Date && !IsConfidential(column), series);
            xIndex = xIndex >= 0 ? xIndex : FirstIndex(table, column => column.Type == ColumnType.Number && !IsConfidential(column) && (kind == ChartKind.Scatter || values.Count > 0 || NumberCount(table) > 1), series);
        }

        if (series.Count == 0)
        {
            series = [.. table.Columns.Select((column, i) => (column, i)).Where(pair => pair.column.Type == ColumnType.Number && pair.i != xIndex && !IsConfidential(pair.column)).Select(pair => pair.i)];
        }

        if (series.Count == 0)
        {
            throw new WidgetException($"\"{table.Name}\" has no number column to draw.", "Link a table with a number column, or add one with Calculate.");
        }

        foreach (var index in series.Where(index => table.Columns[index].Type != ColumnType.Number))
        {
            throw new WidgetException($"\"{table.Columns[index].Name}\" isn't a number column, so it can't be drawn as values.", "Pick number columns in Value columns.");
        }

        // A chart shows its values in the picture, its text, prompts and stored runs, so a Confidential column's values
        // can't be drawn; its labels are masked instead (redaction at the source, DEC-079).
        foreach (var index in series.Where(index => IsConfidential(table.Columns[index])))
        {
            throw new WidgetException($"\"{table.Columns[index].Name}\" is confidential, so its values can't be drawn.", "Draw a total or a count made with Calculate instead, or pick another column.");
        }

        if (series.Count > ChartSpec.MaxSeries)
        {
            throw new WidgetException($"A chart draws at most {ChartSpec.MaxSeries} value columns; \"{table.Name}\" has {series.Count}.", "Name the ones to draw in Value columns.");
        }

        var xType = xIndex < 0 ? (ColumnType?)null : table.Columns[xIndex].Type;
        // A Confidential x's values never order the points: its labels are masked, and their order would tell (M12.1).
        var hiddenX = xIndex >= 0 && IsConfidential(table.Columns[xIndex]);
        kind = kind != ChartKind.Auto ? kind
            : xType == ColumnType.Date && !hiddenX ? ChartKind.Line
            : xType == ColumnType.Number ? ChartKind.Scatter
            : ChartKind.Bar;
        if (kind == ChartKind.Scatter && xType != ColumnType.Number)
        {
            throw new WidgetException("A scatter needs a number column along the x axis.", "Set X column to a number column, or pick another kind.");
        }

        if (kind == ChartKind.Scatter && hiddenX)
        {
            throw new WidgetException($"\"{table.Columns[xIndex].Name}\" is confidential, so a scatter can't place points by it.", "Pick another X column, or another kind of chart.");
        }

        var rows = table.Rows.Select((row, i) => (row, i)).ToList();
        if (kind == ChartKind.Line && xType == ColumnType.Date && !hiddenX)
        {
            rows = [.. rows.OrderBy(pair => pair.row[xIndex] is DateTimeOffset date ? date : DateTimeOffset.MaxValue)];
        }

        if (kind == ChartKind.Scatter)
        {
            rows = [.. rows.Where(pair => pair.row[xIndex] is not null)];
        }

        if (rows.Count > ChartSpec.MaxLabels && kind != ChartKind.Pie)
        {
            throw new WidgetException($"\"{table.Name}\" has {rows.Count} rows; a chart draws at most {ChartSpec.MaxLabels}.", "Group the rows with Calculate first, such as by month or by client.");
        }

        var labels = rows.Select(pair => xIndex < 0 ? (pair.i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : Label(table.Columns[xIndex], pair.row[xIndex])).ToList();
        var data = series.Select(index => new ChartSeries(table.Columns[index].Name, [.. rows.Select(pair => (decimal?)pair.row[index])])).ToList();
        if (kind == ChartKind.Pie)
        {
            (labels, data) = Slices(labels, data[0]);
        }

        var xLabel = xIndex < 0 ? "row" : table.Columns[xIndex].Name;
        var yLabel = data.Count == 1 ? data[0].Name : string.Empty;
        return new ChartSpec(kind, title.Length > 0 ? title : $"{string.Join(", ", data.Select(item => item.Name))} by {xLabel}", xLabel, yLabel, labels, data)
        {
            X = kind == ChartKind.Scatter ? [.. rows.Select(pair => (decimal?)pair.row[xIndex])] : null,
        };
    }

    // The biggest slices first; past the limit, the rest add up to "Other". Empty and negative values aren't slices.
    private static (List<string> Labels, List<ChartSeries> Series) Slices(List<string> labels, ChartSeries series)
    {
        if (series.Values.Any(value => value < 0))
        {
            throw new WidgetException($"A pie can't show the negative values in \"{series.Name}\".", "Use a bar chart, or filter the negative rows out.");
        }

        var slices = labels.Zip(series.Values, (label, value) => (label, value: value ?? 0)).Where(slice => slice.value > 0).OrderByDescending(slice => slice.value).ToList();
        if (slices.Count > MaxSlices)
        {
            slices = [.. slices.Take(MaxSlices - 1), ("Other", slices.Skip(MaxSlices - 1).Sum(slice => slice.value))];
        }

        return ([.. slices.Select(slice => slice.label)], [new ChartSeries(series.Name, [.. slices.Select(slice => (decimal?)slice.value)])]);
    }

    /// <summary>The longest label kept in a spec.</summary>
    public const int MaxLabelLength = 200;

    // A Confidential column's values are masked, like everywhere a table is shown (DEC-079).
    private static string Label(TableColumn column, object? cell) =>
        cell is null ? "(empty)" : SensitivityHints.CellText(column, cell) is { Length: > MaxLabelLength } longer ? longer[..MaxLabelLength] + "…" : SensitivityHints.CellText(column, cell);

    private static int Find(Table table, string name) =>
        table.IndexOf(name) is >= 0 and var index ? index
            : throw new WidgetException(
                $"\"{table.Name}\" has no column \"{name}\".",
                "Pick one of: " + string.Join(", ", table.Columns.Select(column => column.Name)) + ".");

    private static bool IsConfidential(TableColumn column) => column.Sensitivity == Sensitivity.Confidential;

    private static int FirstIndex(Table table, Func<TableColumn, bool> fits, IReadOnlyList<int> taken)
    {
        for (var i = 0; i < table.Columns.Count; i++)
        {
            if (fits(table.Columns[i]) && !taken.Contains(i))
            {
                return i;
            }
        }

        return -1;
    }

    private static int NumberCount(Table table) => table.Columns.Count(column => column.Type == ColumnType.Number);
}
