using NeuRail.Core.Data;

namespace NeuRail.Core.Tests.Data;

/// <summary>The Table data type (R2.9): its checks, its limits and its text form.</summary>
public sealed class TableTests
{
    private static readonly DateTimeOffset Day = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly Table Invoices = new(
        "Invoices",
        [new("client", ColumnType.Text), new("amount", ColumnType.Number), new("issued", ColumnType.Date), new("paid", ColumnType.YesNo)],
        [["Acme | Co\nLtd", 120.5m, Day, true], [null, null, null, false]]);

    [Fact]
    public void Constructor_ValidTable_KeepsItsShape()
    {
        Assert.Equal("Invoices", Invoices.Name);
        Assert.Equal(4, Invoices.Columns.Count);
        Assert.Equal(2, Invoices.Rows.Count);
        Assert.Null(Invoices.Sources);
        Assert.False(Invoices.Truncated);
        Assert.Equal(1, Invoices.IndexOf("AMOUNT"));
        Assert.Equal(-1, Invoices.IndexOf("nope"));
    }

    [Fact]
    public void With_OtherColumnsAndRows_KeepsTheNameAndWhatTheReadLeftOut()
    {
        var read = new Table("Invoices", Invoices.Columns, Invoices.Rows) { Truncated = true, TotalRows = 5_000 };

        var one = read.With([read.Columns[1] with { Sensitivity = Sensitivity.Confidential }], [[1m]], [[null]]);

        Assert.Equal("Invoices", one.Name);
        Assert.True(one.Truncated);
        Assert.Equal(5_000, one.TotalRows);
        Assert.Equal(Sensitivity.Confidential, Assert.Single(one.Columns).Sensitivity);
        Assert.Equal(1m, Assert.Single(Assert.Single(one.Rows)));
        Assert.NotNull(one.Sources);
        Assert.Null(Invoices.With(Invoices.Columns, Invoices.Rows).Sources);
        Assert.Throws<ArgumentException>(() => read.With(read.Columns, [[1m]]));
    }

    [Fact]
    public void Constructor_CopiesTheRows()
    {
        var row = new object?[] { 1m };
        var table = new Table("T", [new("n", ColumnType.Number)], [row]);

        row[0] = 2m;

        Assert.Equal(1m, table.Rows[0][0]);
    }

    public static TheoryData<string, IReadOnlyList<TableColumn>, IReadOnlyList<IReadOnlyList<object?>>, string> Invalid => new()
    {
        { " ", [], [], "name" },
        { new string('t', TableLimits.MaxNameLength + 1), [], [], "name" },
        { "T", [new("a", ColumnType.Text), new("A", ColumnType.Number)], [], "Two columns" },
        { "T", [new("", ColumnType.Text)], [], "Each column" },
        { "T", [new("a", (ColumnType)99)], [], "Each column" },
        { "T", [new("a", ColumnType.Number)], [["1"]], "isn't a number" },
        { "T", [new("a", ColumnType.Date)], [[1m]], "isn't a date" },
        { "T", [new("a", ColumnType.YesNo)], [["yes"]], "isn't yes or no" },
        { "T", [new("a", ColumnType.Text)], [[1m]], "isn't text" },
        { "T", [new("a", ColumnType.Text)], [["x", "y"]], "has 2 cells" },
        { "T", [new("a", ColumnType.Text)], [[new string('x', TableLimits.MaxCellLength + 1)]], "longer than" },
        { "T", [.. Enumerable.Range(0, TableLimits.MaxColumns + 1).Select(i => new TableColumn($"c{i}", ColumnType.Text))], [], "at most" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Constructor_InvalidTable_Throws(string name, IReadOnlyList<TableColumn> columns, IReadOnlyList<IReadOnlyList<object?>> rows, string message) =>
        Assert.Contains(message, Assert.Throws<ArgumentException>(() => new Table(name, columns, rows)).Message, StringComparison.Ordinal);

    [Fact]
    public void Constructor_TooManyRows_Throws()
    {
        var rows = Enumerable.Range(0, TableLimits.MaxRows + 1).Select(_ => (IReadOnlyList<object?>)[null]).ToList();

        Assert.Throws<ArgumentException>(() => new Table("T", [new("a", ColumnType.Text)], rows));
    }

    [Fact]
    public void Constructor_Sources_MustMatchTheRows()
    {
        var citation = new Citation(1, "Docs", "a.md", "Line 3", "Acme");
        var table = new Table("T", [new("a", ColumnType.Text)], [["Acme"]], [[citation]]);

        Assert.Same(citation, table.Sources![0][0]);
        Assert.Throws<ArgumentException>(() => new Table("T", [new("a", ColumnType.Text)], [["Acme"]], [[citation, null]]));
        Assert.Throws<ArgumentException>(() => new Table("T", [new("a", ColumnType.Text)], [["Acme"]], []));
    }

    [Theory]
    [InlineData("x", ColumnType.Text)]
    [InlineData(true, ColumnType.YesNo)]
    public void TypeOf_KnowsTheCellTypes(object value, ColumnType type) => Assert.Equal(type, Table.TypeOf(value));

    [Fact]
    public void TypeOf_NumbersDatesAndOthers()
    {
        Assert.Equal(ColumnType.Number, Table.TypeOf(1m));
        Assert.Equal(ColumnType.Date, Table.TypeOf(Day));
        Assert.Null(Table.TypeOf(null));
        Assert.Null(Table.TypeOf(1));
        Assert.True(Table.Fits(null, ColumnType.Date));
    }

    [Theory]
    [InlineData("sales 2026.csv", "sales_2026")]
    [InlineData("invoices.db", "invoices")]
    [InlineData("2026.csv", "T_2026")]
    [InlineData("!!!", "Table")]
    [InlineData(null, "Table")]
    [InlineData("Invoices", "Invoices")]
    public void NameFrom_MakesAName(string? text, string name) => Assert.Equal(name, Table.NameFrom(text));

    [Fact]
    public void TableToText_WritesTheSchemaAndAMarkdownTable()
    {
        var text = (string)BuiltInDataTypes.TableToText.Convert(Invoices);

        Assert.Equal(
            """
            Invoices · 2 rows · client (text), amount (number), issued (date), paid (yes/no)

            | client | amount | issued | paid |
            |---|---:|---|---|
            | Acme \| Co Ltd | 120.5 | 2026-03-01 | yes |
            |  |  |  | no |
            """.ReplaceLineEndings("\n"),
            text);
    }

    [Fact]
    public void TableToText_LongTable_StopsAtTheTextRows()
    {
        var rows = Enumerable.Range(0, TableLimits.TextRows + 5).Select(i => (IReadOnlyList<object?>)[(decimal)i]).ToList();
        var text = (string)BuiltInDataTypes.TableToText.Convert(new Table("T", [new("n", ColumnType.Number)], rows) { Truncated = true });

        Assert.StartsWith($"T · {TableLimits.TextRows + 5} rows (more in the source) · n (number)", text, StringComparison.Ordinal);
        Assert.EndsWith("…and 5 more rows.", text, StringComparison.Ordinal);
    }

    // R9.3: a cut is said with both numbers when the read counted the source's rows.
    [Fact]
    public void Cut_SaysBothNumbers_WhenTheSourceWasCounted()
    {
        var rows = Enumerable.Range(0, 1_200).Select(i => (IReadOnlyList<object?>)[(decimal)i]).ToList();
        TableColumn[] columns = [new("n", ColumnType.Number)];

        Assert.Null(new Table("T", columns, rows).Cut);
        Assert.Null(new Table("T", columns, rows) { TotalRows = 5_000 }.Cut);
        Assert.Equal("1,200 of 5,000 rows", new Table("T", columns, rows) { Truncated = true, TotalRows = 5_000 }.Cut);
        Assert.Equal("the first 1,200 rows", new Table("T", columns, rows) { Truncated = true }.Cut);
        Assert.Equal("the first 1,200 rows", new Table("T", columns, rows) { Truncated = true, TotalRows = 1_200 }.Cut);
    }

    [Fact]
    public void TableToText_CountedCut_SaysBothNumbers()
    {
        var text = (string)BuiltInDataTypes.TableToText.Convert(new Table("T", [new("n", ColumnType.Number)], [[1m], [2m]]) { Truncated = true, TotalRows = 5_000 });

        Assert.StartsWith("T · 2 of 5,000 rows · n (number)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TableToText_NoColumns_IsTheSchemaLine() =>
        Assert.Equal("Empty · 0 rows · ", (string)BuiltInDataTypes.TableToText.Convert(new Table("Empty", [], [])) + " ");

    [Fact]
    public void TableToText_DateWithTime_KeepsTheTime()
    {
        var text = (string)BuiltInDataTypes.TableToText.Convert(new Table("T", [new("at", ColumnType.Date)], [[new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero)]]));

        Assert.Contains("2026-03-01T09:30:00.0000000+00:00", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_Default_LinksTableToText()
    {
        Assert.Same(BuiltInDataTypes.Table, DataTypeRegistry.Default.Find(typeof(Table)));
        Assert.Same(BuiltInDataTypes.TableToText, DataTypeRegistry.Default.FindConverter("table", "text"));
    }
}
