using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>Table cells as artifact JSON (DEC-092): each column type writes and reads back the same value; anything else reads as empty.</summary>
public sealed class ArtifactJsonTests
{
    public static TheoryData<object?, ColumnType> Cells => new()
    {
        { "Acme", ColumnType.Text },
        { 12.5m, ColumnType.Number },
        { new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), ColumnType.Date },
        { true, ColumnType.YesNo },
    };

    [Theory]
    [MemberData(nameof(Cells))]
    public void Cell_WrittenThenRead_IsTheSame(object? value, ColumnType type) =>
        Assert.Equal(value, ArtifactJson.Cell(ArtifactJson.Cell(value), type));

    [Theory]
    [InlineData(ColumnType.Number)]
    [InlineData(ColumnType.Date)]
    [InlineData(ColumnType.YesNo)]
    public void Cell_TextInAnotherColumnType_ReadsAsEmpty(ColumnType type) =>
        Assert.Null(ArtifactJson.Cell(JsonValue.Create("not that"), type));

    [Fact]
    public void Cell_NotAValue_ReadsAsEmpty()
    {
        Assert.Null(ArtifactJson.Cell(new JsonArray(), ColumnType.Text));
        Assert.Null(ArtifactJson.Cell(null, ColumnType.Text));
        Assert.Null(ArtifactJson.Cell(JsonValue.Create(5), ColumnType.Text));
    }

    [Fact]
    public void Cell_OtherValue_IsWrittenAsText() => Assert.Equal("7", ArtifactJson.Cell(7)!.GetValue<string>());

    [Fact]
    public void Cell_Null_IsNull() => Assert.Null(ArtifactJson.Cell((object?)null));
}
