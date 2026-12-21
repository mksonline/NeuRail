using System.Globalization;
using System.Text.RegularExpressions;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Media.Presentation;

/// <summary>A slide's chart: how to draw it, its spec, and for a pivot the table (cut and full).</summary>
internal sealed record SlideChart(DeckChartKind Kind, ChartSpec Spec, bool Chosen)
{
    /// <summary>For a pivot: the table as shown (at most <see cref="ChartChooser.PivotRows"/> × <see cref="ChartChooser.PivotColumns"/> plus totals).</summary>
    public PivotTable? Pivot { get; init; }

    /// <summary>What the choice was based on, for the decision's evidence.</summary>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>A pivot computed by NeuRail: PowerPoint has none, so it is a native table with totals.</summary>
internal sealed record PivotTable(
    string RowName, string ColumnName, string ValueName, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows, IReadOnlyList<string> FullHeader, IReadOnlyList<IReadOnlyList<string>> Full)
{
    /// <summary>Whether rows or columns were cut on the slide (FCH8207); the full table then goes on an appendix slide.</summary>
    public bool Cut => Full.Count != Rows.Count || FullHeader.Count != Header.Count;
}

/// <summary>
/// Picks and builds a slide's chart (spec "Choosing a chart when CHART does not say"): the CHART text when it names a kind,
/// else the data's shape. Rows are grouped by the category, amounts summed and rates averaged with weights; a pie keeps
/// up to 6 parts (or "top N"), the rest as Other; a pivot is cut to 8 rows and 6 columns.
/// </summary>
internal static partial class ChartChooser
{
    public const int PivotRows = 8;
    public const int PivotColumns = 6;
    public const int MaxPieParts = 6;
    public const int LinePeriods = 8;

    public static SlideChart? Choose(string? chart, SlideTable data)
    {
        var table = data.Table;
        var text = chart ?? string.Empty;
        var measures = Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].Type == ColumnType.Number).ToList();
        var dimensions = Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].Type is ColumnType.Text or ColumnType.Date or ColumnType.YesNo).ToList();
        if (measures.Count == 0 || dimensions.Count == 0 || table.Rows.Count == 0)
        {
            return null;
        }

        var named = Named(text);
        var pivot = named == DeckChartKind.PivotTable || named is null && dimensions.Count >= 2 && measures.Count == 1;
        if (pivot && dimensions.Count >= 2)
        {
            return PivotOf(text, data, dimensions, measures[0], chosen: named is null);
        }

        var category = Pick(text, @"\bby\s+(?<name>[^.,;]+)", table, dimensions) ?? dimensions[0];
        var (labels, series) = Group(data, category, measures);
        var timeLike = labels.All(label => TimePattern().IsMatch(label)) || table.Columns[category].Type == ColumnType.Date;
        var kind = named ?? (measures.Count >= 2 ? DeckChartKind.ClusteredBar
            : timeLike ? (labels.Count > LinePeriods ? DeckChartKind.Line : DeckChartKind.Column)
            : DeckChartKind.Bar);
        if (kind == DeckChartKind.Bar && measures.Count >= 2)
        {
            kind = DeckChartKind.ClusteredBar;
        }

        if (kind is DeckChartKind.Pie or DeckChartKind.Donut)
        {
            (labels, series) = PieParts(labels, series[0], Top(text));
        }
        else if (kind == DeckChartKind.Bar && !timeLike)
        {
            (labels, series) = SortedByValue(labels, series);
        }

        var spec = new ChartSpec(Map(kind), string.Empty, table.Columns[category].Name, measures.Count == 1 ? table.Columns[measures[0]].Name : string.Empty, labels, series);
        var reason = named is null
            ? $"{measures.Count} measure{(measures.Count == 1 ? string.Empty : "s")} over {labels.Count} {(timeLike ? "periods" : "categories")} of {table.Columns[category].Name}"
            : $"CHART: {text}";
        return new SlideChart(kind, spec, named is null) { Reason = reason };
    }

    // The kind the CHART text names, or null.
    internal static DeckChartKind? Named(string text) =>
        text.Length == 0 ? null
        : PivotWord().IsMatch(text) ? DeckChartKind.PivotTable
        : Word(text, "donut|doughnut") ? DeckChartKind.Donut
        : Word(text, "pie") ? DeckChartKind.Pie
        : Word(text, "waterfall|bridge") ? DeckChartKind.Waterfall
        : Word(text, "clustered|grouped|side by side") ? DeckChartKind.ClusteredBar
        : Word(text, "line|trend") ? DeckChartKind.Line
        : Word(text, "column") ? DeckChartKind.Column
        : Word(text, "bar|bars") ? DeckChartKind.Bar
        : null;

    // A ChartKind for the spec, so the shared chart code draws something close: the deck writer reads DeckChartKind.
    private static ChartKind Map(DeckChartKind kind) => kind switch
    {
        DeckChartKind.Line => ChartKind.Line,
        DeckChartKind.Pie or DeckChartKind.Donut => ChartKind.Pie,
        _ => ChartKind.Bar,
    };

    private static bool Word(string text, string words) => Regex.IsMatch(text, $@"\b({words})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // "top 5" in the CHART text, or the default part count.
    private static int Top(string text) =>
        TopPattern().Match(text) is { Success: true } top && int.TryParse(top.Groups["n"].Value, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 20 ? n + 1 : MaxPieParts;

    // A column the CHART text names after a phrase such as "by Region" or "Rows: Region", matched like DATA columns.
    private static int? Pick(string text, string pattern, Table table, List<int> candidates)
    {
        if (Regex.Match(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) is not { Success: true } match)
        {
            return null;
        }

        var names = candidates.Select(i => table.Columns[i].Name).ToList();
        var found = ColumnMatcher.Find(match.Groups["name"].Value.Trim(), names);
        return found.Index >= 0 ? candidates[found.Index] : null;
    }

    // Rows grouped by the category in first-seen order: amounts summed, rates averaged with the first amount as weight.
    private static (List<string> Labels, List<ChartSeries> Series) Group(SlideTable data, int category, List<int> measures)
    {
        var table = data.Table;
        var order = new List<string>();
        var groups = new Dictionary<string, List<IReadOnlyList<object?>>>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            var label = SourceTable.AsText(row[category]) ?? string.Empty;
            if (!groups.TryGetValue(label, out var list))
            {
                groups[label] = list = [];
                order.Add(label);
            }

            list.Add(row);
        }

        if (order.Count > ChartSpec.MaxLabels)
        {
            order = order[..ChartSpec.MaxLabels];
        }

        var weight = measures.FirstOrDefault(i => !IsRate(data, i), -1);
        var series = measures.Take(ChartSpec.MaxSeries).Select(m => new ChartSeries(table.Columns[m].Name, [.. order.Select(label => Combine(groups[label], m, IsRate(data, m) ? weight : -2))])).ToList();
        return (order, series);
    }

    private static bool IsRate(SlideTable data, int column) => column < data.Columns.Count && data.Columns[column].IsRate;

    // weight -2: sum; -1: plain mean; else weighted by that column.
    private static decimal? Combine(List<IReadOnlyList<object?>> rows, int column, int weight)
    {
        var values = rows.Select(row => (Value: row[column] as decimal?, Weight: weight >= 0 ? row[weight] as decimal? ?? 0 : 1)).Where(pair => pair.Value is not null).ToList();
        if (values.Count == 0)
        {
            return null;
        }

        if (weight == -2)
        {
            return values.Sum(pair => pair.Value!.Value);
        }

        var total = values.Sum(pair => pair.Weight);
        return total == 0 ? values.Average(pair => pair.Value!.Value) : values.Sum(pair => pair.Value!.Value * pair.Weight) / total;
    }

    private static (List<string>, List<ChartSeries>) PieParts(List<string> labels, ChartSeries series, int parts)
    {
        var ranked = labels.Select((label, i) => (Label: label, Value: series.Values[i] ?? 0)).OrderByDescending(part => part.Value).ToList();
        if (ranked.Count <= parts)
        {
            return ([.. ranked.Select(part => part.Label)], [new ChartSeries(series.Name, [.. ranked.Select(part => (decimal?)part.Value)])]);
        }

        var kept = ranked.Take(parts - 1).ToList();
        var other = ranked.Skip(parts - 1).Sum(part => part.Value);
        return ([.. kept.Select(part => part.Label), "Other"], [new ChartSeries(series.Name, [.. kept.Select(part => (decimal?)part.Value), other])]);
    }

    private static (List<string>, List<ChartSeries>) SortedByValue(List<string> labels, List<ChartSeries> series)
    {
        var order = Enumerable.Range(0, labels.Count).OrderByDescending(i => series[0].Values[i] ?? decimal.MinValue).ToList();
        return ([.. order.Select(i => labels[i])], [.. series.Select(one => new ChartSeries(one.Name, [.. order.Select(i => one.Values[i])]))]);
    }

    private static SlideChart PivotOf(string text, SlideTable data, List<int> dimensions, int measure, bool chosen)
    {
        var table = data.Table;
        var rowDim = Pick(text, @"\brows?\s*:\s*(?<name>[^.;]+)", table, dimensions) ?? dimensions[0];
        var colDim = Pick(text, @"\bcolumns?\s*:\s*(?<name>[^.;]+)", table, [.. dimensions.Where(i => i != rowDim)]) ?? dimensions.First(i => i != rowDim);
        var valueCol = Pick(text, @"\bvalues?\s*:\s*(?:sum|total|average|count)?\s*(?:of\s+)?(?<name>[^.;]+)", table, [.. Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].Type == ColumnType.Number)]) ?? measure;
        var rate = IsRate(data, valueCol);
        var rowKeys = new List<string>();
        var colKeys = new List<string>();
        var cells = new Dictionary<(string, string), List<decimal>>();
        foreach (var row in table.Rows)
        {
            var r = SourceTable.AsText(row[rowDim]) ?? string.Empty;
            var c = SourceTable.AsText(row[colDim]) ?? string.Empty;
            if (!rowKeys.Contains(r))
            {
                rowKeys.Add(r);
            }

            if (!colKeys.Contains(c))
            {
                colKeys.Add(c);
            }

            if (row[valueCol] is decimal value)
            {
                if (!cells.TryGetValue((r, c), out var list))
                {
                    cells[(r, c)] = list = [];
                }

                list.Add(value);
            }
        }

        decimal? Cell(string r, string c) => cells.TryGetValue((r, c), out var list) ? (rate ? list.Average() : list.Sum()) : null;
        decimal RowTotal(string r) => colKeys.Sum(c => Cell(r, c) ?? 0);
        decimal ColTotal(string c) => rowKeys.Sum(r => Cell(r, c) ?? 0);
        var rowsByTotal = rowKeys.OrderByDescending(RowTotal).ToList();
        var colsByTotal = colKeys.OrderByDescending(ColTotal).ToList();
        var format = data.Columns.Count > valueCol ? data.Columns[valueCol].Format : null;

        List<IReadOnlyList<string>> Build(IReadOnlyList<string> rows, IReadOnlyList<string> cols)
        {
            var result = new List<IReadOnlyList<string>>();
            foreach (var r in rows)
            {
                result.Add([r, .. cols.Select(c => NumberText.Format(Cell(r, c), format)), .. rate ? Array.Empty<string>() : [NumberText.Format(RowTotal(r), format)]]);
            }

            if (!rate)
            {
                result.Add(["Total", .. cols.Select(c => NumberText.Format(ColTotal(c), format)), NumberText.Format(rows.Sum(RowTotal), format)]);
            }

            return result;
        }

        var shownCols = colsByTotal.Count > PivotColumns ? colsByTotal[..PivotColumns] : colKeys;
        var shownRows = rowsByTotal.Count > PivotRows ? rowsByTotal[..PivotRows] : rowsByTotal;
        string[] header = [table.Columns[rowDim].Name, .. shownCols, .. rate ? Array.Empty<string>() : ["Total"]];
        var full = Build(rowsByTotal, colKeys);
        var shown = Build(shownRows, shownCols);
        string[] fullHeader = [table.Columns[rowDim].Name, .. colKeys, .. rate ? Array.Empty<string>() : ["Total"]];
        var pivotTable = new PivotTable(table.Columns[rowDim].Name, table.Columns[colDim].Name, table.Columns[valueCol].Name, header, shown, fullHeader, full);
        var spec = new ChartSpec(ChartKind.Bar, string.Empty, table.Columns[rowDim].Name, table.Columns[valueCol].Name, shownRows, [.. shownCols.Select(c => new ChartSeries(c, [.. shownRows.Select(r => Cell(r, c))]))]);
        return new SlideChart(DeckChartKind.PivotTable, spec, chosen)
        {
            Pivot = pivotTable,
            Reason = chosen ? $"two dimensions ({table.Columns[rowDim].Name}, {table.Columns[colDim].Name}) and one measure ({table.Columns[valueCol].Name})" : $"CHART: {text}",
        };
    }

    [GeneratedRegex(@"\bpivot\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PivotWord();

    [GeneratedRegex(@"\btop\s+(?<n>\d{1,2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TopPattern();

    [GeneratedRegex(@"^(q[1-4]|h[12]|fy\s?\d{2,4}|\d{4}(-\d{2})?(-\d{2})?|(jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\.?)(\s+\d{2,4})?$|^\d{4}\s*q[1-4]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();
}
