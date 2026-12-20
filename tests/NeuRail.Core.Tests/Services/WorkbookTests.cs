using NeuRail.Core.Services;

namespace NeuRail.Core.Tests.Services;

/// <summary>Workbook cells and areas (R3.5).</summary>
public sealed class WorkbookTests
{
    [Theory]
    [InlineData("A1", 0, 0, 0, 0)]
    [InlineData("$B$2:$C$10", 1, 1, 9, 2)]
    [InlineData("C10:B2", 1, 1, 9, 2)]
    public void CellArea_TryParse_ReadsReferences(string text, int top, int left, int bottom, int right)
    {
        Assert.True(CellArea.TryParse(text, out var area));
        Assert.Equal(new CellArea(top, left, bottom, right), area);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A0")]
    [InlineData("ABCD1")]
    [InlineData("A1:B")]
    [InlineData("A1:B2:C3")]
    public void CellArea_TryParse_RefusesBadReferences(string text) => Assert.False(CellArea.TryParse(text, out _));

    [Theory]
    [InlineData(0, 0, "A1")]
    [InlineData(11, 5, "F12")]
    [InlineData(0, 27, "AB1")]
    public void CellArea_Reference_WritesAddresses(int row, int column, string expected) => Assert.Equal(expected, CellArea.Reference(row, column));

    [Fact]
    public void Sheet_CountsAndFindsCells()
    {
        var sheet = new WorkbookSheet("S", [new WorkbookCell(0, 0, "a"), new WorkbookCell(2, 3, 1m) { Formula = true }, new WorkbookCell(1, 1, null) { Formula = true }], []);

        Assert.Equal((3, 4), (sheet.RowCount, sheet.ColumnCount));
        Assert.Equal(1m, sheet.At(2, 3)!.Value);
        Assert.Null(sheet.At(5, 5));
        Assert.True(sheet.At(1, 1)!.Uncached);
        Assert.False(sheet.At(2, 3)!.Uncached);
        Assert.Equal((0, 0), (new WorkbookSheet("E", [], []).RowCount, new WorkbookSheet("E", [], []).ColumnCount));
        Assert.True(new CellArea(1, 1, 2, 2).Contains(2, 1));
        Assert.False(new CellArea(1, 1, 2, 2).Contains(3, 1));
    }
}
