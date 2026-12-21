using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Parsers;
using NeuRail.TestKit.Media;

namespace NeuRail.Infrastructure.Tests.Parsers;

/// <summary>The workbook reader (R3.5): cached values with formats, merged areas, Excel Tables, defined names and CSV.</summary>
public sealed class OpenXmlWorkbookReaderTests
{
    private readonly OpenXmlWorkbookReader _reader = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadAsync_SalesWorkbook_KeepsValuesFormatsMergesAndTables()
    {
        var book = await _reader.ReadAsync(new MemoryStream(SteeringFixture.SalesWorkbook()), "Sales_Ops_2026.xlsx", Token);

        Assert.Equal(["Orders", "Regions"], book.Sheets.Select(sheet => sheet.Name));
        var orders = book.Sheet("orders")!;
        Assert.Contains(new CellArea(0, 4, 0, 5), orders.Merged);
        Assert.Equal("Revenue", orders.At(0, 4)!.Value);
        Assert.Equal("Actual", orders.At(1, 4)!.Value);
        Assert.Equal("$#,##0", orders.At(2, 4)!.Format);
        var margin = orders.At(2, 6)!;
        Assert.True(margin.Formula);
        Assert.False(margin.Uncached);
        Assert.Equal(0.25m, margin.Value);
        Assert.Equal("0%", margin.Format);
        var table = Assert.Single(book.Tables);
        Assert.Equal(("RegionList", "Regions", new CellArea(0, 0, 7, 2)), (table.Name, table.Sheet, table.Area));
        Assert.Same(table, book.Area("regionlist"));
        Assert.Null(book.Sheet("Nope"));
    }

    [Fact]
    public async Task ReadAsync_BudgetWorkbook_MarksTheUncachedFormulaAndReadsTheDefinedNameAndDates()
    {
        var book = await _reader.ReadAsync(new MemoryStream(SteeringFixture.BudgetWorkbook()), "Program_Budget_2026.xlsx", Token);

        var budget = book.Sheet("Budget")!;
        var external = budget.At(11, 5)!;
        Assert.True(external.Uncached);
        Assert.Equal("F12", external.Reference);
        var name = Assert.Single(book.Names);
        Assert.Equal(("BudgetTable", "Budget", new CellArea(0, 0, 16, 4)), (name.Name, name.Sheet, name.Area));
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), book.Sheet("Milestones")!.At(1, 1)!.Value);
    }

    [Fact]
    public async Task ReadAsync_Csv_ReadsNumbersPercentagesMoneyAndDates()
    {
        var csv = "Quarter,Revenue,Margin,Price,Day\nQ1,1200.5,25%,$3,2026-01-31\nQ2,,n/a,x,\n";

        var book = await _reader.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(csv)), "sales.csv", Token);

        var sheet = Assert.Single(book.Sheets);
        Assert.Equal("sales", sheet.Name);
        Assert.Equal(1200.5m, sheet.At(1, 1)!.Value);
        Assert.Equal((0.25m, "0%"), (sheet.At(1, 2)!.Value, sheet.At(1, 2)!.Format));
        Assert.Equal((3m, "$#,##0"), (sheet.At(1, 3)!.Value, sheet.At(1, 3)!.Format));
        Assert.Equal(new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero), sheet.At(1, 4)!.Value);
        Assert.Null(sheet.At(2, 1));
        Assert.Equal("n/a", sheet.At(2, 2)!.Value);
    }

    [Fact]
    public async Task ReadAsync_HiddenSheetsRowsWithoutIndexesAndOddNames_ReadsWhatASlideCanUse()
    {
        var book = await _reader.ReadAsync(new MemoryStream(OddWorkbook()), "odd.xlsx", Token);

        var sheet = Assert.Single(book.Sheets); // the hidden and very hidden sheets are left out
        Assert.Equal("Sales 2026", sheet.Name);
        Assert.Equal("Region", sheet.At(0, 0)!.Value); // a shared string, in a row without an index
        Assert.Equal("Units", sheet.At(0, 1)!.Value); // no cell reference: the next column
        Assert.Equal(true, sheet.At(1, 0)!.Value);
        Assert.Equal("text result", sheet.At(1, 1)!.Value);
        Assert.Null(sheet.At(1, 2)); // an error value
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero), sheet.At(1, 3)!.Value);
        Assert.Equal((42m, (string?)null), (sheet.At(1, 4)!.Value, sheet.At(1, 4)!.Format)); // a style past the end has no format
        Assert.Null(sheet.At(1, 5)); // an empty inline string
        Assert.Empty(sheet.Merged); // a merge with a bad reference is skipped
        Assert.Equal("Sales", Assert.Single(book.Tables).Name); // no display name: the name
        var name = Assert.Single(book.Names);
        Assert.Equal(("Units", "Sales 2026", new CellArea(0, 1, 1, 1)), (name.Name, name.Sheet, name.Area));
    }

    [Fact]
    public async Task ReadAsync_NoSheets_IsAnEmptyWorkbook()
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            document.AddWorkbookPart().Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
        }

        var book = await _reader.ReadAsync(new MemoryStream(buffer.ToArray()), "empty.xlsx", Token);

        Assert.Empty(book.Sheets);
        Assert.Empty(book.Names);
    }

    [Fact]
    public async Task ReadAsync_NotAWorkbook_Fails() =>
        await Assert.ThrowsAsync<WidgetException>(() => _reader.ReadAsync(new MemoryStream([1, 2, 3]), "broken.xlsx", Token));

    // One visible sheet with unusual cells, a hidden and a very hidden sheet, a table without a display name and odd names.
    private static byte[] OddWorkbook()
    {
        using var buffer = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(buffer, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            var strings = workbook.AddNewPart<SharedStringTablePart>();
            strings.SharedStringTable = new SharedStringTable(new SharedStringItem(new Text("Region")), new SharedStringItem(new Text("Units")));
            var styles = workbook.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = new Stylesheet(new CellFormats(new CellFormat(), new CellFormat { NumberFormatId = 22, ApplyNumberFormat = true }));
            var visible = workbook.AddNewPart<WorksheetPart>();
            visible.Worksheet = new Worksheet(
                new SheetData(
                    new Row(
                        new Cell { DataType = CellValues.SharedString, CellValue = new CellValue("0") },
                        new Cell { DataType = CellValues.SharedString, CellValue = new CellValue("1") }),
                    new Row(
                        new Cell { CellReference = "A2", DataType = CellValues.Boolean, CellValue = new CellValue("1") },
                        new Cell { CellReference = "B2", DataType = CellValues.String, CellFormula = new CellFormula("\"text \"&\"result\""), CellValue = new CellValue("text result") },
                        new Cell { CellReference = "C2", DataType = CellValues.Error, CellValue = new CellValue("#DIV/0!") },
                        new Cell { CellReference = "D2", StyleIndex = 1, CellValue = new CellValue("46082.5") },
                        new Cell { CellReference = "E2", StyleIndex = 9, CellValue = new CellValue("42") },
                        new Cell { CellReference = "F2", DataType = CellValues.InlineString, InlineString = new InlineString(new Text(string.Empty)) })
                    { RowIndex = 2 }),
                new MergeCells(new MergeCell { Reference = "nope" }) { Count = 1 });
            var table = visible.AddNewPart<TableDefinitionPart>();
            table.Table = new Table(new TableColumns(new TableColumn { Id = 1, Name = "Region" }, new TableColumn { Id = 2, Name = "Units" }) { Count = 2 }) { Id = 1, Name = "Sales", Reference = "A1:B2" };
            visible.Worksheet.Append(new TableParts(new TablePart { Id = visible.GetIdOfPart(table) }) { Count = 1 });
            var hidden = workbook.AddNewPart<WorksheetPart>();
            hidden.Worksheet = new Worksheet(new SheetData());
            var veryHidden = workbook.AddNewPart<WorksheetPart>();
            veryHidden.Worksheet = new Worksheet(new SheetData());
            workbook.Workbook.Append(
                new Sheets(
                    new Sheet { Id = workbook.GetIdOfPart(visible), SheetId = 1, Name = "Sales 2026" },
                    new Sheet { Id = workbook.GetIdOfPart(hidden), SheetId = 2, Name = "Hidden", State = SheetStateValues.Hidden },
                    new Sheet { Id = workbook.GetIdOfPart(veryHidden), SheetId = 3, Name = "Secret", State = SheetStateValues.VeryHidden }),
                new DefinedNames(
                    new DefinedName { Name = "_xlnm.Print_Area", Text = "'Sales 2026'!$A$1:$B$2" },
                    new DefinedName { Name = "Quiet", Hidden = true, Text = "'Sales 2026'!$A$1:$A$2" },
                    new DefinedName { Name = "Units", Text = "'Sales 2026'!$B$1:$B$2" },
                    new DefinedName { Name = "Elsewhere", Text = "Missing!$A$1:$A$2" },
                    new DefinedName { Name = "Rate", Text = "0.05" }));
        }

        return buffer.ToArray();
    }
}
