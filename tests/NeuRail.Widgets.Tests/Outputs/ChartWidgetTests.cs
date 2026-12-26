using System.Xml.Linq;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Outputs;

/// <summary>Chart (R2.13): columns and kind picked from the table, every kind drawn, and SVG built from escaped text only.</summary>
public sealed class ChartWidgetTests
{
    private static readonly Table Summary = new(
        "Summary",
        [new("client", ColumnType.Text), new("Billed", ColumnType.Number), new("Remaining", ColumnType.Number)],
        [["Acme", 200.5m, 299.5m], ["Globex", 200m, 100m], ["Initech", 0m, -20m]]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Auto_DrawsBarsOverTheTextColumnAndPublishesTheChart()
    {
        var harness = Harness(Summary, w => w.Values = "Remaining");

        await harness.RunAsync(Token);

        var chart = harness.Output(w => w.Chart)!;
        Assert.Equal(ChartKind.Bar, chart.Spec.Kind);
        Assert.Equal(["Acme", "Globex", "Initech"], chart.Spec.Labels);
        Assert.Equal("Remaining by client", chart.Spec.Title);
        Assert.Equal([299.5m, 100m, -20m], Assert.Single(chart.Spec.Series).Values);
        var published = Assert.Single(harness.Published);
        Assert.Same(chart, published.Value);
        Assert.Equal("Remaining by client", published.Title);
        Assert.Equal(3, Svg(chart).Descendants(Ns + "rect").Count(rect => (string?)rect.Attribute("fill") == ChartSvg.Palette[0]));
    }

    [Fact]
    public async Task Execute_QuestionLinked_BecomesTheTitleWhenTitleIsEmpty()
    {
        var harness = Harness(Summary).WithInput(w => w.Question, "What is left to bill?");

        await harness.RunAsync(Token);

        var chart = harness.Output(w => w.Chart)!;
        Assert.Equal("What is left to bill?", chart.Spec.Title);
        Assert.Equal(["Billed", "Remaining"], chart.Spec.Series.Select(series => series.Name));
        Assert.Contains("What is left to bill?", Svg(chart).Descendants(Ns + "title").Single().Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_DateColumn_DrawsALineInDateOrder()
    {
        var day = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sales = new Table("Sales", [new("day", ColumnType.Date), new("amount", ColumnType.Number)], [[day.AddDays(2), 3m], [day, 1m], [day.AddDays(1), null], [day.AddDays(3), 4m]]);
        var harness = Harness(sales);

        await harness.RunAsync(Token);

        var chart = harness.Output(w => w.Chart)!;
        Assert.Equal(ChartKind.Line, chart.Spec.Kind);
        Assert.Equal(["2027-01-01", "2027-01-02", "2027-01-03", "2027-01-04"], chart.Spec.Labels);
        Assert.Single(Svg(chart).Descendants(Ns + "polyline")); // the empty value breaks the line; one point alone isn't a line
    }

    [Fact]
    public async Task Execute_TwoNumberColumns_DrawsAScatter()
    {
        var points = new Table("Points", [new("x", ColumnType.Number), new("y", ColumnType.Number)], [[1m, 2m], [null, 3m], [3m, 1m]]);
        var harness = Harness(points);

        await harness.RunAsync(Token);

        var chart = harness.Output(w => w.Chart)!;
        Assert.Equal(ChartKind.Scatter, chart.Spec.Kind);
        Assert.Equal([1m, 3m], chart.Spec.X!);
        Assert.Equal(2, Svg(chart).Descendants(Ns + "circle").Count());
    }

    [Fact]
    public async Task Execute_Stacked_DrawsASegmentPerValue()
    {
        var harness = Harness(Summary, w => w.Kind = ChartKind.Stacked);

        await harness.RunAsync(Token);

        var chart = harness.Output(w => w.Chart)!;
        Assert.Equal(ChartKind.Stacked, chart.Spec.Kind);
        var segments = Svg(chart).Descendants(Ns + "rect").Count(rect => ChartSvg.Palette.Contains((string?)rect.Attribute("fill")) && (string?)rect.Attribute("width") != "10");
        Assert.Equal(5, segments); // Initech's 0 is no segment
    }

    [Fact]
    public async Task Execute_Pie_FoldsTheSmallestSlicesIntoOther()
    {
        var rows = Enumerable.Range(1, 10).Select(i => (IReadOnlyList<object?>)[$"c{i}", (decimal)i]).ToList();
        var harness = Harness(new Table("Shares", [new("name", ColumnType.Text), new("share", ColumnType.Number)], rows), w => w.Kind = ChartKind.Pie);

        await harness.RunAsync(Token);

        var spec = harness.Output(w => w.Chart)!.Spec;
        Assert.Equal(ChartData.MaxSlices, spec.Labels.Count);
        Assert.Equal("Other", spec.Labels[^1]);
        Assert.Equal(1m + 2m + 3m, spec.Series[0].Values[^1]);
        Assert.Equal(ChartData.MaxSlices, Svg(harness.Output(w => w.Chart)!).Descendants(Ns + "path").Count());
    }

    [Fact]
    public async Task Execute_PieWithANegativeValue_Fails()
    {
        var harness = Harness(Summary, w =>
        {
            w.Kind = ChartKind.Pie;
            w.Values = "Remaining";
        });

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("negative", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_HostileText_IsEscapedSoTheSvgHasNoScript()
    {
        var hostile = new Table(
            "Evil",
            [new("name", ColumnType.Text), new("value", ColumnType.Number)],
            [["<script>alert(1)</script>", 1m], ["\" onload=\"alert(2)", 2m], ["&amp;\u0001x", 3m]]);
        var harness = Harness(hostile, w => w.Title = "</title><script>alert(3)</script>");

        await harness.RunAsync(Token);

        var svg = harness.Output(w => w.Chart)!.Svg;
        var document = XDocument.Parse(svg);
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName is "script" or "foreignObject" or "a" or "image" or "use" or "style");
        Assert.DoesNotContain(document.Descendants().Attributes(), attribute => attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase) || attribute.Value.Contains("javascript", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("&lt;/title&gt;&lt;script&gt;", svg, StringComparison.Ordinal);
        Assert.Contains("&amp;amp;x", svg, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing", null, "has no column \"missing\"")]
    [InlineData(null, "client", "isn't a number column")]
    public async Task Execute_BadColumn_FailsWithTheColumns(string? x, string? values, string expected)
    {
        var harness = Harness(Summary, w =>
        {
            w.X = x;
            w.Values = values;
        });

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(expected, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoNumberColumn_Fails()
    {
        var harness = Harness(new Table("Names", [new("name", ColumnType.Text)], [["a"]]));

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("no number column", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ScatterOverText_Fails()
    {
        var harness = Harness(Summary, w =>
        {
            w.Kind = ChartKind.Scatter;
            w.X = "client";
        });

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("number column along the x axis", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_TooManyRows_AsksToGroupFirst()
    {
        var rows = Enumerable.Range(0, ChartSpec.MaxLabels + 1).Select(i => (IReadOnlyList<object?>)[$"r{i}", 1m]).ToList();
        var harness = Harness(new Table("Big", [new("name", ColumnType.Text), new("value", ColumnType.Number)], rows));

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("Group the rows", failure.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoTable_Fails() =>
        await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<ChartWidget>().RunAsync(Token));

    [Fact]
    public async Task Execute_AHubAndARequest_DrawsTheRowsItsAgentWorksOut()
    {
        var model = new ScriptedChatClient("""[{"department":"HR","people":3},{"department":"IT","people":12}]""");
        var harness = new WidgetTestHarness<ChartWidget>(w => w.Request = "The people in each department.", services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .WithAgent(TestAgents.On("Local", "llama3.2")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" });

        await harness.RunAsync(Token);

        var spec = harness.Output(w => w.Chart)!.Spec;
        Assert.Equal((ChartKind.Bar, "department"), (spec.Kind, spec.XLabel));
        Assert.Equal([3m, 12m], spec.Series.Single().Values);
        Assert.Contains("The people in each department.", model.Requests.Single().Messages.Last().Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ATableAndAHub_DrawsTheTableAndAsksNoModel()
    {
        var model = new ScriptedChatClient();
        var harness = new WidgetTestHarness<ChartWidget>(w => w.Request = "Anything.", services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .WithAgent(TestAgents.On("Local", "llama3.2")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.Table, Summary);

        await harness.RunAsync(Token);

        Assert.Equal(3, harness.Output(w => w.Chart)!.Spec.Labels.Count);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public void Validate_TooManyValueColumnsOrALongTitle_AreErrors()
    {
        var widget = new ChartWidget { Values = string.Join(',', Enumerable.Range(0, ChartSpec.MaxSeries + 1).Select(i => $"v{i}")), Title = new string('t', 201) };

        Assert.Equal(["title", "values"], WidgetValidator.Validate(widget).Select(issue => issue.Path));
    }

    [Theory]
    [InlineData(0, 10, 0, 10, 2)]
    [InlineData(-20, 299.5, -100, 300, 100)]
    [InlineData(0, 0, 0, 1, 0.2)]
    public void Ticks_Range_IsRoundedAndHoldsZero(double low, double high, double min, double max, double step) =>
        Assert.Equal((min, max, step), ChartSvg.Ticks(low, high));

    [Fact]
    public void ChartToText_Chart_WritesItsData()
    {
        var spec = new ChartSpec(ChartKind.Bar, "Left | to bill", "client", "Remaining", ["Acme"], [new ChartSeries("Remaining", [299.5m])]);

        var text = (string)BuiltInDataTypes.ChartToText.Convert(new Chart(spec, "<svg/>"));

        Assert.Equal("Chart · bar · Left \\| to bill\n\n| client | Remaining |\n|---|---:|\n| Acme | 299.5 |", text);
    }

    [Fact]
    public void Widget_WithSettings_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<ChartWidget>(w =>
        {
            w.Kind = ChartKind.Stacked;
            w.Title = "Remaining by client";
            w.X = "client";
            w.Values = "Billed, Remaining";
        });

    private static readonly XNamespace Ns = "http://www.w3.org/2000/svg";

    private static XDocument Svg(Chart chart) => XDocument.Parse(chart.Svg);

    [Fact]
    public async Task Execute_ConfidentialLabels_AreMasked()
    {
        var people = new Table("People", [new("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new("Billed", ColumnType.Number)], [["ana@x.io", 2m], [null, 1m]]);
        var harness = Harness(people, w => { w.X = "email"; w.Values = "Billed"; });

        await harness.RunAsync(Token);

        Assert.Equal([SensitivityHints.Mask, "(empty)"], harness.Output(w => w.Chart)!.Spec.Labels);
    }

    [Fact]
    public async Task Execute_ConfidentialValues_AreRefusedOrLeftOut()
    {
        var pay = new Table(
            "Pay",
            [new("client", ColumnType.Text), new("salary", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }, new("Billed", ColumnType.Number)],
            [["Acme", 90000m, 2m], ["Globex", 80000m, 1m]]);

        var named = await Assert.ThrowsAsync<WidgetException>(() => Harness(pay, w => w.Values = "salary").RunAsync(Token));
        var scatter = await Assert.ThrowsAsync<WidgetException>(() => Harness(pay, w => { w.Kind = ChartKind.Scatter; w.X = "salary"; w.Values = "Billed"; }).RunAsync(Token));
        var auto = Harness(pay);
        await auto.RunAsync(Token);

        Assert.Contains("salary", named.Message, StringComparison.Ordinal);
        Assert.Contains("confidential", scatter.Message, StringComparison.Ordinal);
        Assert.Equal(["Billed"], auto.Output(w => w.Chart)!.Spec.Series.Select(series => series.Name));
        Assert.DoesNotContain("90000", auto.Output(w => w.Chart)!.Spec.Series.SelectMany(series => series.Values).Select(value => $"{value}"));
    }

    [Theory]
    [InlineData(ChartKind.Line)]
    [InlineData(ChartKind.Auto)]
    public async Task Execute_ConfidentialDateX_DoesNotOrderThePoints(ChartKind kind)
    {
        // Masked labels in date order would still tell the dates' order (M12e): rows keep the table's order.
        var visits = new Table(
            "Visits",
            [new("born", ColumnType.Date) { Sensitivity = Sensitivity.Confidential }, new("Billed", ColumnType.Number)],
            [[new DateTimeOffset(1990, 5, 1, 0, 0, 0, TimeSpan.Zero), 1m], [new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero), 2m], [new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero), 3m]]);
        var harness = Harness(visits, w => { w.Kind = kind; w.X = "born"; w.Values = "Billed"; });

        await harness.RunAsync(Token);

        var spec = harness.Output(w => w.Chart)!.Spec;
        Assert.Equal([1m, 2m, 3m], spec.Series[0].Values);
        Assert.All(spec.Labels, label => Assert.Equal(SensitivityHints.Mask, label));
        Assert.Equal(kind == ChartKind.Auto ? ChartKind.Bar : ChartKind.Line, spec.Kind);
    }

    private static WidgetTestHarness<ChartWidget> Harness(Table table, Action<ChartWidget>? configure = null) =>
        new WidgetTestHarness<ChartWidget>(configure).WithInput(w => w.Table, table);
}
