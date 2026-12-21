using NeuRail.Widgets.Media.Shared;
using NeuRail.Core.Data;
using NeuRail.Widgets.Media.Presentation;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>Presentation's deck rules (spec "Choosing a chart", "Layout and text", "Speaker notes"): chart choice, pivots, text limits, spoken text and number formats.</summary>
public sealed class DeckHelpersTests
{
    private static readonly SourceColumn[] SalesColumns = [new("Quarter", ColumnType.Text, null, 0), new("Revenue › Actual", ColumnType.Number, "$#,##0", 1), new("Revenue › Target", ColumnType.Number, "$#,##0", 2)];

    [Fact]
    public void Choose_TwoMeasuresOverQuarters_IsAClusteredBarGroupedByQuarter()
    {
        var data = Data(SalesColumns, ["Q1", 100m, 90m], ["Q1", 50m, 40m], ["Q2", 200m, 180m]);

        var chart = ChartChooser.Choose(null, data)!;

        Assert.Equal(DeckChartKind.ClusteredBar, chart.Kind);
        Assert.True(chart.Chosen);
        Assert.Equal(["Q1", "Q2"], chart.Spec.Labels);
        Assert.Equal([150m, 200m], chart.Spec.Series[0].Values);
        Assert.Equal("Quarter", chart.Spec.XLabel);
    }

    [Fact]
    public void Choose_BarChartTextWithTwoMeasures_IsClustered()
    {
        var chart = ChartChooser.Choose("Bar chart comparing Revenue › Actual with Revenue › Target for each Quarter.", Data(SalesColumns, ["Q1", 1m, 2m]))!;

        Assert.Equal(DeckChartKind.ClusteredBar, chart.Kind);
        Assert.False(chart.Chosen);
    }

    [Theory]
    [InlineData(9, DeckChartKind.Line)]
    [InlineData(4, DeckChartKind.Column)]
    public void Choose_OneMeasureOverTime_IsALineAboveEightPeriodsElseColumns(int months, DeckChartKind kind)
    {
        string[] names = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep"];
        var data = Data([new("Month", ColumnType.Text, null, 0), new("Orders", ColumnType.Number, null, 1)], [.. names.Take(months).Select((name, i) => new object?[] { name, (decimal)i })]);

        Assert.Equal(kind, ChartChooser.Choose(null, data)!.Kind);
    }

    [Fact]
    public void Choose_OneMeasureAcrossCategories_IsABarSortedByValue()
    {
        var data = Data([new("Region", ColumnType.Text, null, 0), new("Orders", ColumnType.Number, null, 1)], ["North", 5m], ["Ontario", 50m], ["Quebec", 20m]);

        var chart = ChartChooser.Choose(null, data)!;

        Assert.Equal(DeckChartKind.Bar, chart.Kind);
        Assert.Equal(["Ontario", "Quebec", "North"], chart.Spec.Labels);
    }

    [Fact]
    public void Choose_PieWithTopFive_GroupsTheRestAsOther()
    {
        var rows = Enumerable.Range(1, 7).Select(i => new object?[] { $"R{i}", (decimal)(100 - i) }).ToArray();
        var data = Data([new("Region Name", ColumnType.Text, null, 0), new("Revenue › Actual", ColumnType.Number, null, 1)], rows);

        var chart = ChartChooser.Choose("Pie chart of total Revenue › Actual by Region. Show the top 5 regions; group the rest as Other.", data)!;

        Assert.Equal(DeckChartKind.Pie, chart.Kind);
        Assert.Equal(["R1", "R2", "R3", "R4", "R5", "Other"], chart.Spec.Labels);
        Assert.Equal(93m + 94m, chart.Spec.Series[0].Values[5]);
    }

    [Theory]
    [InlineData("A donut of it", DeckChartKind.Donut)]
    [InlineData("Waterfall from plan to actual", DeckChartKind.Waterfall)]
    [InlineData("A line chart", DeckChartKind.Line)]
    [InlineData("Column chart", DeckChartKind.Column)]
    [InlineData("Something nice", null)]
    public void Named_ReadsTheKindFromTheChartText(string text, DeckChartKind? kind) => Assert.Equal(kind, ChartChooser.Named(text));

    [Fact]
    public void Choose_PivotText_SumsRowsByColumnsWithTotalsAndCutsBigTables()
    {
        var rows = new List<object?[]>();
        for (var r = 0; r < 10; r++)
        {
            rows.Add([$"Region {r}", "Online", (decimal)(r + 1)]);
            rows.Add([$"Region {r}", "Store", 1m]);
        }

        var data = Data([new("Region Name", ColumnType.Text, null, 0), new("Channel", ColumnType.Text, null, 1), new("Orders", ColumnType.Number, null, 2)], [.. rows]);

        var chart = ChartChooser.Choose("Pivot table. Rows: Region. Columns: Channel. Values: sum of Orders.", data)!;

        var pivot = chart.Pivot!;
        Assert.Equal(DeckChartKind.PivotTable, chart.Kind);
        Assert.Equal(["Region Name", "Online", "Store", "Total"], pivot.Header);
        Assert.Equal(ChartChooser.PivotRows + 1, pivot.Rows.Count);
        Assert.Equal(["Region 9", "10", "1", "11"], pivot.Rows[0]);
        Assert.Equal(["Total", "55", "10", "65"], pivot.Full[^1]);
        Assert.True(pivot.Cut);
    }

    [Fact]
    public void Choose_NoMeasure_IsNoChart() =>
        Assert.Null(ChartChooser.Choose(null, Data([new("Name", ColumnType.Text, null, 0)], ["a"])));

    [Fact]
    public void Headline_LongerThanTwelveWords_IsCutBeforeAWeakWord()
    {
        var (text, original) = SlideTextFitter.Headline("Revenue grew in every single quarter this year and the third quarter beat the target by a lot.");

        Assert.Equal("Revenue grew in every single quarter this year and the third quarter", text);
        Assert.NotNull(original);
        Assert.Equal(("Q3 beat target by 12%", (string?)null), SlideTextFitter.Headline("Q3 beat target by 12%."));
    }

    [Fact]
    public void Bullets_MoreThanFive_KeepsFiveAndReportsTheRest()
    {
        var (bullets, originals) = SlideTextFitter.Bullets(["a", "b", "c", "d", "e", "f", "one two three four five six seven eight nine ten eleven twelve thirteen"]);

        Assert.Equal(["a", "b", "c", "d", "e"], bullets);
        Assert.Equal(2, originals.Count);
    }

    [Theory]
    [InlineData("Approve phase 2 funding of $1.2M today.", "Approve phase 2 funding of 1.2 million dollars today.")]
    [InlineData("Q3 is the standout – 12% above target.", "Q three is the standout, twelve percent above target.")]
    [InlineData("We spent €4,500 and 45.5% more.", "We spent 4500 euros and 45.5 percent more.")]
    [InlineData("Orders reached 4,500,000 this year.", "Orders reached 4.5 million this year.")]
    [InlineData("A 2.5B market and 300K users.", "A 2.5 billion market and 300 thousand users.")]
    public void Of_English_SpeaksMoneyPercentLargeNumbersAndQuarters(string display, string spoken) => Assert.Equal(spoken, SpokenText.Of(display, "en-CA"));

    [Fact]
    public void Of_OtherLanguage_KeepsTheDisplayText() => Assert.Equal("Q3: 12 %", SpokenText.Of("Q3: 12 %", "fr-CA"));

    [Theory]
    [InlineData("12", "twelve")]
    [InlineData("45", "forty-five")]
    [InlineData("40", "forty")]
    [InlineData("150", "150")]
    [InlineData("2.5", "2.5")]
    public void Number_SmallWholeNumbersInWords(string digits, string words) => Assert.Equal(words, SpokenText.Number(digits));

    [Theory]
    [InlineData(1234.5, "$#,##0", "$1,235")]
    [InlineData(0.25, "0%", "25%")]
    [InlineData(0.125, "0.0%", "12.5%")]
    [InlineData(-50.0, "£#,##0.00", "-£50.00")]
    [InlineData(1500.25, null, "1,500.25")]
    [InlineData(null, "0%", "")]
    public void Format_ByTheCellFormat(double? value, string? format, string text) => Assert.Equal(text, NumberText.Format((decimal?)value, format));

    [Theory]
    [InlineData(1_200_000, "$#,##0", "$1.2M")]
    [InlineData(0.15, "0%", "15%")]
    [InlineData(45_000, null, "45K")]
    [InlineData(4_500, null, "4,500")]
    [InlineData(2_500_000_000, "€#,##0", "€2.5B")]
    [InlineData(12.5, null, "12.5")]
    public void Compact_ForNotesAndHeadlines(double value, string? format, string text) => Assert.Equal(text, NumberText.Compact((decimal)value, format));

    [Fact]
    public void Choose_PivotOfARate_AveragesCellsWithoutTotals()
    {
        var data = Data(
            [new("Region", ColumnType.Text, null, 0), new("Channel", ColumnType.Text, null, 1), new("Margin %", ColumnType.Number, "0%", 2)],
            ["West", "Online", 0.2m], ["West", "Online", 0.4m], ["East", "Store", 0.5m], ["East", "Online", null]);

        var pivot = ChartChooser.Choose(null, data)!.Pivot!;

        Assert.Equal(["Region", "Online", "Store"], pivot.Header);
        Assert.Equal(["East", "", "50%"], pivot.Rows[0]);
        Assert.Equal(["West", "30%", ""], pivot.Rows[1]);
        Assert.False(pivot.Cut);
    }

    [Fact]
    public void Choose_PivotNamesAColumnThatIsntThere_FallsBackToTheFirstOnes()
    {
        var data = Data([new("Region", ColumnType.Text, null, 0), new("Channel", ColumnType.Text, null, 1), new("Orders", ColumnType.Number, null, 2)], ["West", "Online", 3m]);

        var chart = ChartChooser.Choose("Pivot table. Rows: Galaxy. Columns: Planet. Values: Moons.", data)!;

        Assert.Equal(("Region", "Channel", "Orders"), (chart.Pivot!.RowName, chart.Pivot.ColumnName, chart.Pivot.ValueName));
        Assert.False(chart.Chosen);
        Assert.StartsWith("CHART: ", chart.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Choose_RateWithoutAnAmount_IsAPlainMean()
    {
        var data = Data([new("Region", ColumnType.Text, null, 0), new("Margin %", ColumnType.Number, "0%", 1)], ["West", 0.2m], ["West", 0.4m], ["East", null]);

        var chart = ChartChooser.Choose("Bar chart by Region", data)!;

        Assert.Equal(["West", "East"], chart.Spec.Labels);
        Assert.Equal([0.3m, null], chart.Spec.Series[0].Values);
    }

    [Fact]
    public void Choose_RateWeightedByZeroAmounts_IsAPlainMean()
    {
        var data = Data([new("Region", ColumnType.Text, null, 0), new("Orders", ColumnType.Number, null, 1), new("Margin %", ColumnType.Number, "0%", 2)], ["West", 0m, 0.2m], ["West", 0m, 0.4m]);

        var chart = ChartChooser.Choose("Clustered bars", data)!;

        Assert.Equal(0.3m, chart.Spec.Series.Single(series => series.Name == "Margin %").Values[0]);
    }

    [Fact]
    public void Choose_ManyCategories_KeepsTheChartLimit()
    {
        var rows = Enumerable.Range(1, ChartSpec.MaxLabels + 5).Select(i => new object?[] { $"Item {i}", (decimal)i }).ToArray();

        var chart = ChartChooser.Choose("Column chart", Data([new("Item", ColumnType.Text, null, 0), new("Count", ColumnType.Number, null, 1)], rows))!;

        Assert.Equal(ChartSpec.MaxLabels, chart.Spec.Labels.Count);
    }

    [Theory]
    [InlineData("Donut chart, top 3", DeckChartKind.Donut, 4)]
    [InlineData("Pie chart, top 40", DeckChartKind.Pie, 5)]
    [InlineData("Pie chart, top 2", DeckChartKind.Pie, 3)]
    public void Choose_PieParts_FollowTheTopAsked(string text, DeckChartKind kind, int labels)
    {
        var data = Data([new("Region", ColumnType.Text, null, 0), new("Sales", ColumnType.Number, null, 1)], ["A", 5m], ["B", 4m], ["C", 3m], ["D", 2m], ["E", 1m]);

        var chart = ChartChooser.Choose(text, data)!;

        Assert.Equal((kind, labels), (chart.Kind, chart.Spec.Labels.Count));
    }

    [Fact]
    public void Choose_DateCategory_IsTimeLike()
    {
        var data = Data([new("Day", ColumnType.Date, null, 0), new("Visits", ColumnType.Number, null, 1)], [new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), 3m], [new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), 4m]);

        Assert.Equal(DeckChartKind.Column, ChartChooser.Choose(null, data)!.Kind);
    }

    [Fact]
    public void Of_EmptyOrDecimalMoney_IsReadable()
    {
        Assert.Equal(string.Empty, SpokenText.Of(string.Empty, "en"));
        Assert.Equal("It cost 12.50 dollars and 1.5 percent.", SpokenText.Of("It cost $12.50 and 1.5%.", "en"));
        Assert.Equal("12.5", SpokenText.Number("12.5"));
        Assert.Equal("x1", SpokenText.Number("x1"));
        Assert.Equal("150", SpokenText.Number("150"));
    }

    private static SlideTable Data(SourceColumn[] columns, params object?[][] rows) =>
        new(new Table("t", [.. columns.Select(column => new TableColumn(column.Name, column.Type))], [.. rows.Select(row => (IReadOnlyList<object?>)row)]), columns, ["Sales › Orders: …"]);
}
