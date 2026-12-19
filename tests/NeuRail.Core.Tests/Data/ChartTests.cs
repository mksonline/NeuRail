using NeuRail.Core.Data;

namespace NeuRail.Core.Tests.Data;

/// <summary>The chart data type (R2.13): its spec and its text form.</summary>
public sealed class ChartTests
{
    [Fact]
    public void ChartToText_Bar_WritesTheKindTitleAndData()
    {
        var spec = new ChartSpec(ChartKind.Bar, "Left | to bill", "client", "Remaining", ["Acme", "Globex"], [new ChartSeries("Remaining", [299.5m, null])]);

        var text = BuiltInDataTypes.ChartToText.Convert(new Chart(spec, "<svg/>"));

        Assert.Equal("Chart · bar · Left \\| to bill\n\n| client | Remaining |\n|---|---:|\n| Acme | 299.5 |\n| Globex |  |", text);
    }

    [Fact]
    public void ChartToText_ScatterWithoutTitle_AddsTheXColumn()
    {
        var spec = new ChartSpec(ChartKind.Scatter, string.Empty, string.Empty, "y", ["1"], [new ChartSeries("y", [2m])]) { X = [1.5m] };

        var text = BuiltInDataTypes.ChartToText.Convert(new Chart(spec, "<svg/>"));

        Assert.Equal("Chart · scatter\n\n| label | x | y |\n|---|---:|---:|\n| 1 | 1.5 | 2 |", text);
    }

    [Fact]
    public void ChartToText_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => BuiltInDataTypes.ChartToText.Convert(null!));

    [Fact]
    public void ChartDataType_IsChartToText()
    {
        Assert.Equal(("chart", typeof(Chart)), (BuiltInDataTypes.Chart.Id, BuiltInDataTypes.Chart.ClrType));
        Assert.Equal(("chart", "text"), (BuiltInDataTypes.ChartToText.FromDataType, BuiltInDataTypes.ChartToText.ToDataType));
    }
}
