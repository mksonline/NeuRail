using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Infrastructure.Parsers;

namespace NeuRail.Infrastructure.Tests.Parsers;

/// <summary>The cell helpers shared by the spreadsheet parser and the workbook reader: references, formats and values.</summary>
public sealed class XlsxCellsTests
{
    private static readonly List<string> Strings = ["first", "second"];

    private static readonly List<string?> Formats = [null, "m/d/yyyy", "h:mm:ss", "$#,##0"];

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("bc12", 54)]
    [InlineData("XFD3", 16383)]
    [InlineData("ABCD1", null)]
    [InlineData("12", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ColumnIndex_ReadsTheLetters(string? reference, int? column) => Assert.Equal(column, XlsxCells.ColumnIndex(reference));

    [Theory]
    [InlineData("BC12", 11)]
    [InlineData("A1", 0)]
    [InlineData("A0", null)]
    [InlineData("A", null)]
    [InlineData("A12345678", null)]
    [InlineData("A1x", null)]
    [InlineData(null, null)]
    public void RowIndex_ReadsTheDigits(string? reference, int? row) => Assert.Equal(row, XlsxCells.RowIndex(reference));

    [Theory]
    [InlineData("yyyy-mm-dd", true)]
    [InlineData("d-mmm", true)]
    [InlineData("[Red]0.00", false)]
    [InlineData("\"day\"0", false)]
    [InlineData("[$-409]h:mm", false)]
    [InlineData("0%", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsDateCode_LooksOutsideQuotesAndBrackets(string? code, bool date) => Assert.Equal(date, XlsxCells.IsDateCode(code));

    [Fact]
    public void Formats_CustomFirstThenBuiltInThenDates()
    {
        var stylesheet = new Stylesheet(
            new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "0.0x" }, new NumberingFormat { NumberFormatId = 164, FormatCode = "ignored" }),
            new CellFormats(new CellFormat(), new CellFormat { NumberFormatId = 164 }, new CellFormat { NumberFormatId = 9 }, new CellFormat { NumberFormatId = 45 }, new CellFormat { NumberFormatId = 300 }));

        Assert.Equal([null, "0.0x", "0%", "m/d/yyyy", null], XlsxCells.Formats(stylesheet));
        Assert.Empty(XlsxCells.Formats(null));
    }

    [Theory]
    [InlineData(null, "1", null, "second")]
    [InlineData(null, "7", null, "")]
    [InlineData(null, "x", null, "")]
    [InlineData("b", "1", null, "TRUE")]
    [InlineData("b", "0", null, "FALSE")]
    [InlineData("n", "46082", 1u, "2026-03-01")]
    [InlineData("n", "46082.5", 1u, "2026-03-01 12:00:00")]
    [InlineData("n", "0.25", 1u, "06:00:00")]
    [InlineData("n", "1234.5", 3u, "1234.5")]
    [InlineData("n", "not a number", 1u, "not a number")]
    public void Text_ShowsEachKindOfCell(string? type, string raw, uint? style, string text)
    {
        var cell = new Cell { CellValue = new CellValue(raw), StyleIndex = style };
        cell.DataType = type switch
        {
            null => CellValues.SharedString,
            "b" => CellValues.Boolean,
            _ => null,
        };

        Assert.Equal(text, XlsxCells.Text(cell, Strings, Formats));
    }

    [Fact]
    public void Text_InlineString_IsItsText()
    {
        var cell = new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text("inline")) };

        Assert.Equal("inline", XlsxCells.Text(cell, Strings, Formats));
        Assert.Equal(string.Empty, XlsxCells.Text(new Cell { DataType = CellValues.InlineString }, Strings, Formats));
    }

    [Fact]
    public void Typed_EachKind_IsATableValue()
    {
        Assert.Null(XlsxCells.Typed(new Cell(), Strings, Formats));
        Assert.Null(XlsxCells.Typed(new Cell { DataType = CellValues.Error, CellValue = new CellValue("#N/A") }, Strings, Formats));
        Assert.Equal("first", XlsxCells.Typed(new Cell { DataType = CellValues.SharedString, CellValue = new CellValue("0") }, Strings, Formats));
        Assert.Null(XlsxCells.Typed(new Cell { DataType = CellValues.String, CellValue = new CellValue(string.Empty) }, Strings, Formats));
        Assert.Equal(false, XlsxCells.Typed(new Cell { DataType = CellValues.Boolean, CellValue = new CellValue("0") }, Strings, Formats));
        Assert.Equal(12.5m, XlsxCells.Typed(new Cell { CellValue = new CellValue("12.5"), StyleIndex = 3 }, Strings, Formats));
        Assert.Equal("n/a", XlsxCells.Typed(new Cell { CellValue = new CellValue("n/a") }, Strings, Formats));
        Assert.Null(XlsxCells.Typed(new Cell { CellValue = new CellValue(string.Empty) }, Strings, Formats));
        Assert.Equal(9999999m, XlsxCells.Typed(new Cell { CellValue = new CellValue("9999999"), StyleIndex = 1 }, Strings, Formats)); // past the last date: a number
    }

    [Fact]
    public void FormatOf_StyleWithinTheList_IsItsCode()
    {
        Assert.Equal("$#,##0", XlsxCells.FormatOf(new Cell { StyleIndex = 3 }, Formats));
        Assert.Null(XlsxCells.FormatOf(new Cell { StyleIndex = 4 }, Formats));
        Assert.Null(XlsxCells.FormatOf(new Cell(), Formats));
    }
}
