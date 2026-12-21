using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>
/// The rules behind Extract's decisions (DEC-093): how sure a value is, how it reads as text, how a correction is read
/// back as the field's type, and which numbers are offered as alternatives.
/// </summary>
public sealed class ExtractDecisionRulesTests
{
    private static readonly string[] Lines = ["Invoice 7", "Total: 1,250.50", "Due 2026-12-31, paid: yes", "Tax 99"];

    public static TheoryData<object?, string?, double> Confidences => new()
    {
        { null, "anything", 0.5 },
        { "Acme", null, 0.3 },
        { 1250.50m, "Total: 1,250.50", 0.9 },
        { 7m, "Total: 1,250.50", 0.6 },
        { new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero), "Due 2026-12-31", 0.9 },
        { new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), "Due 2026-12-31", 0.6 },
        { true, "paid: yes", 0.6 },
        { "acme", "Client: ACME Corp", 0.9 },
        { "Globex", "Client: ACME Corp", 0.6 },
    };

    [Theory]
    [MemberData(nameof(Confidences))]
    public void Confidence_FollowsTheCitedLineRule(object? value, string? cited, double expected) =>
        Assert.Equal(expected, ExtractDecisions.Confidence(value, cited));

    [Fact]
    public void Text_TypedValues_AreInvariant()
    {
        Assert.Null(ExtractDecisions.Text(null));
        Assert.Equal("1250.5", ExtractDecisions.Text(1250.5m));
        Assert.Equal("2026-12-31", ExtractDecisions.Text(new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(("yes", "no"), (ExtractDecisions.Text(true), ExtractDecisions.Text(false)));
        Assert.Equal("7", ExtractDecisions.Text(7));
    }

    [Theory]
    [InlineData("  ", ColumnType.Number, true, null)]
    [InlineData("-1,250.5", ColumnType.Number, true, "-1250.5")]
    [InlineData("twelve", ColumnType.Number, false, null)]
    [InlineData("2026-12-31", ColumnType.Date, true, "2026-12-31")]
    [InlineData("31/12/2026", ColumnType.Date, false, null)]
    [InlineData("TRUE", ColumnType.YesNo, true, "yes")]
    [InlineData("no", ColumnType.YesNo, true, "no")]
    [InlineData("maybe", ColumnType.YesNo, false, null)]
    [InlineData(" Acme ", ColumnType.Text, true, "Acme")]
    public void TryParse_ReadsTheTextAsTheFieldsType(string text, ColumnType type, bool fits, string? expected)
    {
        Assert.Equal(fits, ExtractDecisions.TryParse(text, type, out var value));
        Assert.Equal(expected, ExtractDecisions.Text(value));
    }

    [Fact]
    public void TryParse_LongText_IsCutToACell()
    {
        Assert.True(ExtractDecisions.TryParse(new string('a', TableLimits.MaxCellLength + 5), ColumnType.Text, out var value));
        Assert.Equal(TableLimits.MaxCellLength, ((string)value!).Length);
    }

    [Fact]
    public void Infer_Number_OffersTheOtherNumbersNearestFirst()
    {
        var field = new ExtractField("Total", ColumnType.Number, string.Empty);

        var inference = ExtractDecisions.Infer("invoice.md", Lines, field, 1250.50m, line: 2, row: 1, modelId: " ");

        Assert.Equal("invoice-md.r02.total", inference.Subject);
        Assert.Equal("model:default", inference.Method);
        Assert.Contains("(row 2)", inference.Question, StringComparison.Ordinal);
        Assert.Equal(["7", "2026", "12"], inference.Alternatives.Select(alternative => alternative.Value).Take(3));
        Assert.Equal(0.25, inference.Alternatives[0].Score);
        Assert.Null(inference.Warning);
    }

    [Fact]
    public void Infer_NotStatedOrLineOutOfRange_HasNoEvidence()
    {
        var field = new ExtractField("Client", ColumnType.Text, string.Empty);

        var missing = ExtractDecisions.Infer("invoice.md", Lines, field, null, line: 9, row: null, modelId: "m");

        Assert.Equal((0.5, IssueCodes.EmptyCitedValues), (missing.Confidence, missing.Warning));
        Assert.Empty(missing.Evidence);
        Assert.Empty(missing.Alternatives);
    }
}
