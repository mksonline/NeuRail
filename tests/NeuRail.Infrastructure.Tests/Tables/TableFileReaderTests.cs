using NeuRail.Core.Data;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Tables;
using Microsoft.Extensions.Options;
using static NeuRail.Infrastructure.Tests.Tables.Workbooks;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>The one reader of table files (DEC-129): which sheet, which header, and what a cell is worth.</summary>
public sealed class TableFileReaderTests
{
    private const string Merge = "<mergeCells count=\"1\"><mergeCell ref=\"{0}\"/></mergeCells>";

    private readonly ByteStores _stores = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "Orders", "book.xlsx#Orders")]
    [InlineData(" ", "Orders", "book.xlsx#Orders")]
    [InlineData(" regions ", "Regions", "book.xlsx#Regions")]
    [InlineData("ARCHIVE", "Archive", "book.xlsx#Archive")]
    public async Task ReadAsync_Sheet_IsFoundByNameInAnyCaseAndTheFirstByDefault(string? sheet, string name, string key)
    {
        var file = await ReadAsync(Create(("Orders", Row(1, "id")), ("Regions", Row(1, "name")), ("!Archive", Row(1, "old"))), sheet);

        Assert.Equal((name, key), (file.Name, file.Key));
        Assert.Null(file.Problem);
    }

    [Fact]
    public async Task ReadAsync_UnknownSheet_ListsTheSheetsThereAre()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Create(("Orders", Row(1, "id")), ("Regions", Row(1, "name"))), "Ordres"));
        var many = await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Create([.. Enumerable.Range(1, 22).Select(i => ($"S{i}", Row(1, "id")))]), "x"));

        Assert.Equal(("\"book.xlsx\" has no sheet named \"Ordres\".", "It has: Orders, Regions."), (exception.Message, exception.Recommendation));
        Assert.EndsWith("S20 and 2 more.", many.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_NothingToRead_SaysWhat()
    {
        Assert.Equal("The sheet \"Orders\" of \"book.xlsx\" is empty.", await FailsAsync(Create(("Orders", Row(1, "  ")))));
        Assert.Equal("\"book.xlsx\" has no sheets with cells.", await FailsAsync(Create()));
        Assert.Equal("\"book.xlsx\" isn't an Excel file NeuRail can read.", await FailsAsync([1, 2, 3]));
        Assert.Equal("\"sales.csv\" is a CSV file, so it has no sheets.", await FailsAsync("a\n1\n"u8.ToArray(), "sales.csv", "Orders"));
        Assert.Contains("its name holds .xlsx#", await FailsAsync(Create(("Orders", Row(1, "id"))), "a.xlsx#b.xlsx"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WorkbookOverTheStoreLimit_IsRefusedAsACsvIs()
    {
        _stores.Files["book.xlsx"] = Create(("Orders", Row(1, "id")));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => Reader(maxBytes: 100).ReadAsync("Data", "book.xlsx", null, 10, Token));

        Assert.StartsWith("\"book.xlsx\" is larger than", exception.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string?> Headers => new()
    {
        { Row(1, "id", "city") + Row(2, 1, "Oslo"), null },
        { Row(1, "id", "city") + Row(4, 1, "Oslo"), null },
        { Row(2, "id") + Row(3, 1), "Row 1 of the sheet \"Orders\" of \"book.xlsx\" is empty, so its columns have no names." },
        { Row(1, "Sales report") + Row(2, "id", "city") + Row(3, 1, "Oslo"), "Column B of the sheet \"Orders\" of \"book.xlsx\" has values but no name in row 1." },
        { $"<sheetData>{Row(1, "Client", null, "city")}{Row(2, "id", "name", "city")}</sheetData>{string.Format(null, Merge, "A1:B1")}", "Row 1 of the sheet \"Orders\" of \"book.xlsx\" has merged cells, so NeuRail can't tell its columns' names." },
        { $"<sheetData>{Row(1, "id", "city")}{Row(2, 1, "Oslo")}</sheetData>{string.Format(null, Merge, "A2:A3")}", null },
        { $"<row r=\"1\">{Cell("A1", "id")}<c r=\"B1\"><f>UPPER(\"x\")</f></c></row>{Row(2, 1, "Oslo")}", "Column B of the sheet \"Orders\" of \"book.xlsx\" has values but no name in row 1." },
    };

    [Theory]
    [MemberData(nameof(Headers))]
    public async Task ReadAsync_Header_IsRow1OrAProblem(string rows, string? problem) =>
        Assert.Equal(problem, (await ReadAsync(Create(("Orders", rows)))).Problem);

    [Fact]
    public async Task ReadAsync_MergedHeaderBelowTheRowCap_IsStillFound()
    {
        var rows = $"<sheetData>{Row(1, "id", "city")}{Row(2, 1, "a")}{Row(3, 2, "b")}{Row(4, 3, "c")}</sheetData>{string.Format(null, Merge, "A1:B1")}";

        var file = await ReadAsync(Create(("Orders", rows)), maxRows: 1);

        Assert.True(file.Truncated);
        Assert.Contains("merged cells", file.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_Formulas_GiveTheirSavedValueAndNameTheCellsWithNone()
    {
        const string Rows = "<row r=\"2\"><c r=\"A2\"><f>1+1</f><v>2</v></c><c r=\"B2\"><f>1+2</f></c><c r=\"C2\" t=\"e\"><f>1/0</f><v>#DIV/0!</v></c><c r=\"D2\" t=\"str\"><f>\"\"</f><v></v></c></row>";

        var file = await ReadAsync(Create(("Orders", Row(1, "a", "b", "c", "d") + Rows)));

        Assert.Equal([2m, null, null, null], file.Rows[0]);
        Assert.Equal(["B2", "C2"], file.Unread);
        Assert.Equal(2, file.UnreadCount);
    }

    [Fact]
    public async Task ReadAsync_ManyCellsWithNoValue_NamesTheFirstFive()
    {
        var file = await ReadAsync(Create(("Orders", Row(1, "a") + string.Concat(Enumerable.Range(2, 8).Select(row => $"<row r=\"{row}\"><c r=\"A{row}\"><f>1</f></c></row>")))));

        Assert.Equal(["A2", "A3", "A4", "A5", "A6"], file.Unread);
        Assert.Equal(8, file.UnreadCount);
    }

    [Fact]
    public async Task ToTable_Cells_AreTypedAndCodesKeepTheirZeros()
    {
        const string Dated = "<c r=\"C2\" s=\"1\"><v>46023</v></c><c r=\"D2\" t=\"b\"><v>1</v></c>";

        var table = (await ReadAsync(Create(("Orders", Row(1, "zip", "amount", "day", "paid") + Row(2, "00123", 12.5).Replace("</row>", Dated + "</row>", StringComparison.Ordinal))))).ToTable();

        Assert.Equal(
            [("zip", ColumnType.Text), ("amount", ColumnType.Number), ("day", ColumnType.Date), ("paid", ColumnType.YesNo)],
            table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(["00123", 12.5m, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), true], table.Rows[0]);
        Assert.Equal("Orders", table.Name);
    }

    [Fact]
    public async Task ReadAsync_DaysCountedFrom1904_AreTheSameDays()
    {
        const string Rows = "<row r=\"2\"><c r=\"A2\" s=\"1\"><v>44561</v></c></row><row r=\"3\"><c r=\"A3\" s=\"1\"><v>2958465</v></c></row>";

        var file = await ReadAsync(Create(from1904: true, ("Orders", Row(1, "day") + Rows)));

        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), file.Rows[0][0]);
        Assert.Equal(["A3"], file.Unread);
    }

    [Fact]
    public async Task ReadAsync_RowCap_CountsOnlyRowsWithValues()
    {
        var bytes = Create(("Orders", Row(1, "id") + Row(2, 1) + Row(3, " ") + Row(4, 2) + Row(5, 3)));

        var capped = await ReadAsync(bytes, maxRows: 2);
        var whole = await ReadAsync(bytes, maxRows: 3);

        Assert.Equal([1m, 2m], capped.Rows.Select(row => row[0]));
        Assert.True(capped.Truncated);
        Assert.Equal((3, false), (whole.Rows.Count, whole.Truncated));
        Assert.Equal((3L, null), (capped.TotalRows, whole.TotalRows));
    }

    // R9.3: past the cap a row is counted when it holds something, as a kept row is: blank text, alone or shared, is no row.
    [Fact]
    public async Task ReadAsync_RowCap_CountsTheRowsItLeaves_NotTheBlankOnes()
    {
        var rows = Row(1, "id") + Row(2, 1) + Row(3, 2) + Row(4, " ") + Row(5, 3) + "<row r=\"6\"><c r=\"A6\" s=\"1\"/></row>"
            + "<row r=\"7\"><c r=\"A7\" t=\"inlineStr\"><is><t>four</t></is></c></row><row r=\"8\"><c r=\"A8\" t=\"inlineStr\"><is><t>  </t></is></c></row>";

        var capped = await ReadAsync(Create(("Orders", rows)), maxRows: 1);

        Assert.Equal((1, true, 4L), (capped.Rows.Count, capped.Truncated, capped.TotalRows));
    }

    [Fact]
    public async Task ReadAsync_CellsOutOfOrderGapsAndPastTheLimit_LandInTheirColumns()
    {
        var rows = $"<row r=\"1\">{Cell("C1", "city")}{Cell("A1", "id")}{Cell("CW1", "far")}</row><row r=\"2\">{Cell("C2", "Oslo")}{Cell("A2", 1)}{Cell("CW2", "x")}</row>";

        var file = await ReadAsync(Create(("Orders", rows)));

        // B holds nothing, so it isn't a column; CW is the 101st, past the limit.
        Assert.Equal(["id", "city"], file.Header);
        Assert.Equal([1m, "Oslo"], file.Rows[0]);
    }

    [Fact]
    public async Task ReadAsync_LongText_IsCutBeforeItIsLookedAt()
    {
        var file = await ReadAsync(Create(("Orders", Row(1, "note") + Row(2, new string(' ', 100_000) + "x") + Row(3, "ok" + new string('y', 100_000)))));

        // The first is blank as far as it is read, so its row is too.
        Assert.Equal(TableLimits.MaxCellLength + 1, Assert.IsType<string>(Assert.Single(file.Rows)[0]).Length);
    }

    [Fact]
    public async Task ReadAsync_RowOfManyCells_StopsWhenCancelled()
    {
        _stores.Files["book.xlsx"] = Create(("Orders", Row(1, "id") + $"<row r=\"2\">{string.Concat(Enumerable.Repeat("<c r=\"A2\"><v>1</v></c>", 400_000))}</row>"));
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var reader = Reader();
        await reader.ReadAsync("Data", "book.xlsx", null, 10, Token);
        soon.CancelAfter(20);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync("Data", "book.xlsx", null, 10, soon.Token));
    }

    [Fact]
    public async Task ReadAsync_WorkbookOfTooManySheets_IsRefused()
    {
        var bytes = Create([.. Enumerable.Range(1, TableFileReader.MaxSheets + 1).Select(i => ($"S{i}", Row(1, "id")))]);

        Assert.Equal("\"book.xlsx\" has more than 200 sheets.", await FailsAsync(bytes));
        await Assert.ThrowsAsync<WidgetException>(() => Reader().ReadAllAsync("Data", "book.xlsx", 1, Token));
    }

    [Fact]
    public async Task ReadAsync_CsvNamedAsAnotherFilesSheet_IsRefused()
    {
        Assert.Contains("its name holds .xlsx#", await FailsAsync("a\n1\n"u8.ToArray(), "a.xlsx#b.csv"), StringComparison.Ordinal);
        await Assert.ThrowsAsync<WidgetException>(() => Reader().ReadAllAsync("Data", "a.xlsx#b.csv", 1, Token));
    }

    [Fact]
    public async Task ReadAllAsync_Workbook_SamplesEverySheetThatHoldsSomething()
    {
        _stores.Files["book.xlsx"] = Create(("Orders", Row(3, "id") + Row(4, 1) + Row(5, 2)), ("Blank", string.Empty), ("!Archive", Row(1, "old")));

        var files = await Reader().ReadAllAsync("Data", "book.xlsx", 1, Token);

        Assert.Equal(["book.xlsx#Orders", "book.xlsx#Archive"], files.Select(file => file.Key));
        Assert.Equal((1, true, null), (files[0].Rows.Count, files[0].Truncated, files[0].Problem));
    }

    [Fact]
    public async Task ReadAllAsync_EmptyFiles_AreNoTables()
    {
        _stores.Files["none.xlsx"] = Create();
        _stores.Files["none.csv"] = [];

        Assert.Empty(await Reader().ReadAllAsync("Data", "none.xlsx", 1, Token));
        Assert.Empty(await Reader().ReadAllAsync("Data", "none.csv", 1, Token));
    }

    private TableFileReader Reader(long maxBytes = 10_000_000) => new(new StoreFileReader(_stores, Options.Create(new DocumentStoreOptions { MaxFileBytes = maxBytes })));

    private Task<TableFile> ReadAsync(byte[] content, string? sheet = null, string path = "book.xlsx", int maxRows = 100)
    {
        _stores.Files[path] = content;
        return Reader().ReadAsync("Data", path, sheet, maxRows, Token);
    }

    private async Task<string> FailsAsync(byte[] content, string path = "book.xlsx", string? sheet = null) =>
        (await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(content, sheet, path))).Message;
}
