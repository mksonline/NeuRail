using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Data;
using NeuRail.Infrastructure.Parsers;
using NeuRail.Infrastructure.Spreadsheets;
using Table = NeuRail.Core.Data.Table;

namespace NeuRail.Infrastructure.Tests.Spreadsheets;

/// <summary>The .xlsx writer (R2.14): a sheet per table, typed cells, text never written as a formula.</summary>
public sealed class OpenXmlSpreadsheetWriterTests
{
    private static readonly Table Summary = new(
        "Summary",
        [new("client", ColumnType.Text), new("Remaining", ColumnType.Number), new("ends", ColumnType.Date), new("late", ColumnType.YesNo)],
        [["Acme", 299.5m, new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), true], ["=1+1\u0001", null, null, null]]);

    private static readonly Table Invoices = new("Invoices", [new("amount", ColumnType.Number)], [[120.5m]]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WriteXlsx_Tables_MakesASheetPerTableThatTheParserReads()
    {
        using var output = new MemoryStream();

        await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([Summary, Invoices], output, Token);

        output.Position = 0;
        var text = (await new SpreadsheetDocumentParser().ParseAsync(output, "summary.xlsx", Token)).Content;
        Assert.Contains("## Sheet: Summary", text, StringComparison.Ordinal);
        Assert.Contains("## Sheet: Invoices", text, StringComparison.Ordinal);
        Assert.Contains("Acme", text, StringComparison.Ordinal);
        Assert.Contains("299.5", text, StringComparison.Ordinal);
        Assert.Contains("2027-03-31", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteXlsx_Cells_AreTypedAndTextIsNeverAFormula()
    {
        using var output = new MemoryStream();

        await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([Summary], output, Token);

        output.Position = 0;
        using var document = SpreadsheetDocument.Open(output, false);
        var sheet = document.WorkbookPart!.WorksheetParts.Single().Worksheet!;
        Assert.Empty(sheet.Descendants<CellFormula>());
        var cells = sheet.Descendants<Row>().ElementAt(1).Elements<Cell>().ToList();
        Assert.Equal(CellValues.InlineString, cells[0].DataType!.Value);
        Assert.Equal(CellValues.Number, cells[1].DataType!.Value);
        Assert.Equal("1", cells[3].CellValue!.Text);
        Assert.Equal("=1+1", sheet.Descendants<Row>().ElementAt(2).Elements<Cell>().First().InlineString!.InnerText);
    }

    [Fact]
    public async Task WriteXlsx_NonSeekableOutput_IsWritten()
    {
        using var inner = new MemoryStream();
        await using var output = new ForwardOnly(inner);

        await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([Invoices], output, Token);

        Assert.True(inner.Length > 0);
    }

    [Fact]
    public async Task WriteXlsx_NoTable_Throws() =>
        await Assert.ThrowsAsync<ArgumentException>(() => new OpenXmlSpreadsheetWriter().WriteXlsxAsync([], new MemoryStream(), Token));

    [Theory]
    [InlineData("Summary", "Summary")]
    [InlineData("a/b:c*d?[e]\\", "abcde")]
    [InlineData("''", "Sheet")]
    [InlineData("A_very_long_table_name_beyond_31_characters", "A_very_long_table_name_beyond_3")]
    public void SheetName_TableName_IsWhatExcelAccepts(string tableName, string expected) =>
        Assert.Equal(expected, OpenXmlSpreadsheetWriter.SheetName(tableName, []));

    [Fact]
    public void SheetName_Taken_AddsANumberWithinTheLimit()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Summary" };
        var longName = new string('x', 40);

        Assert.Equal("summary (2)", OpenXmlSpreadsheetWriter.SheetName("summary", taken));
        Assert.Equal(new string('x', 31), OpenXmlSpreadsheetWriter.SheetName(longName, taken));
        Assert.Equal(new string('x', 27) + " (2)", OpenXmlSpreadsheetWriter.SheetName(longName, taken));
    }

    private sealed class ForwardOnly(Stream inner) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}
