using NeuRail.Core.Data;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>Turning raw rows from a reader into a typed <see cref="Table"/> (R2.9).</summary>
public sealed class TableBuilderTests
{
    [Fact]
    public void Build_RawValuesOfEachKind_InferTheirColumnType()
    {
        var day = new DateOnly(2026, 7, 1);
        var table = TableBuilder.Build(
            "Mixed",
            ["when", "day", "stamp", "flag", "blob", "big", "empty"],
            [],
            [
                [new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Unspecified), day, new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero), true, new byte[] { 1, 2 }, double.PositiveInfinity, DBNull.Value],
            ],
            truncated: false);

        Assert.Equal(
            [ColumnType.Date, ColumnType.Date, ColumnType.Date, ColumnType.YesNo, ColumnType.Text, ColumnType.Text, ColumnType.Text],
            table.Columns.Select(column => column.Type));
        var row = Assert.Single(table.Rows);
        Assert.Equal(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero), row[0]);
        Assert.Equal("(2 bytes of binary data)", row[4]);
        Assert.Null(row[6]);
    }

    [Fact]
    public void Build_HintThatDoesNotFitEveryValue_IsIgnored()
    {
        var table = TableBuilder.Build("T", ["amount"], [ColumnType.Number], [["12"], ["n/a"]], truncated: false);

        Assert.Equal(ColumnType.Text, table.Columns[0].Type);
    }

    [Fact]
    public void Build_YesNoHint_ReadsZeroAndOneButNotTwo()
    {
        var flags = TableBuilder.Build("T", ["paid"], [ColumnType.YesNo], [[1L], [0]], truncated: false);
        var numbers = TableBuilder.Build("T", ["paid"], [ColumnType.YesNo], [[1L], [2]], truncated: false);

        Assert.Equal((ColumnType.YesNo, (object?)true), (flags.Columns[0].Type, flags.Rows[0][0]));
        Assert.Equal(ColumnType.Number, numbers.Columns[0].Type);
    }

    [Fact]
    public void Build_NamesThatAreBlankDuplicatedNumericOrLong_BecomeSafeAndUnique()
    {
        var longName = new string('a', TableLimits.MaxNameLength + 10);
        var table = TableBuilder.Build("T", [" ", "total", "total", "2026", longName, longName], [], [["x", 1, 2, 3, 4, 5]], truncated: false);

        var names = table.Columns.Select(column => column.Name).ToList();
        Assert.Equal("Column1", names[0]);
        Assert.Equal(["total", "total_2", "_2026"], names[1..4]);
        Assert.All(names, name => Assert.True(name.Length <= TableLimits.MaxNameLength));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Build_ShortRowsAndOnlyEmptyCells_GiveEmptyTextCells()
    {
        var table = TableBuilder.Build("T", ["a", "b"], [], [["x"], [null]], truncated: true);

        Assert.Equal(ColumnType.Text, table.Columns[1].Type);
        Assert.All(table.Rows, row => Assert.Null(row[1]));
        Assert.True(table.Truncated);
    }

    [Theory]
    [InlineData("bit", ColumnType.YesNo)]
    [InlineData("date", ColumnType.Date)]
    [InlineData("datetime", ColumnType.Date)]
    [InlineData("datetime2", ColumnType.Date)]
    [InlineData("smalldatetime", ColumnType.Date)]
    [InlineData("DateTimeOffset", ColumnType.Date)]
    [InlineData("tinyint", ColumnType.Number)]
    [InlineData("smallint", ColumnType.Number)]
    [InlineData("int", ColumnType.Number)]
    [InlineData("bigint", ColumnType.Number)]
    [InlineData("decimal", ColumnType.Number)]
    [InlineData("numeric", ColumnType.Number)]
    [InlineData("money", ColumnType.Number)]
    [InlineData("smallmoney", ColumnType.Number)]
    [InlineData("float", ColumnType.Number)]
    [InlineData("real", ColumnType.Number)]
    [InlineData("char", ColumnType.Text)]
    [InlineData("varchar", ColumnType.Text)]
    [InlineData("nchar", ColumnType.Text)]
    [InlineData("nvarchar", ColumnType.Text)]
    [InlineData("text", ColumnType.Text)]
    [InlineData("ntext", ColumnType.Text)]
    [InlineData("uniqueidentifier", ColumnType.Text)]
    [InlineData("xml", ColumnType.Text)]
    [InlineData("varbinary", null)]
    public void SqlServerHint_DeclaredType_GivesTheColumnType(string declared, ColumnType? expected) =>
        Assert.Equal(expected, Engines.SqlServer.ColumnTypeOf(declared));

    [Theory]
    [InlineData("BOOLEAN", ColumnType.YesNo)]
    [InlineData("DATETIME", ColumnType.Date)]
    [InlineData("TIMESTAMP", ColumnType.Date)]
    [InlineData("VARCHAR(20)", ColumnType.Text)]
    [InlineData("CLOB", ColumnType.Text)]
    [InlineData("INTEGER", ColumnType.Number)]
    [InlineData("REAL", ColumnType.Number)]
    [InlineData("FLOAT", ColumnType.Number)]
    [InlineData("DOUBLE PRECISION", ColumnType.Number)]
    [InlineData("DECIMAL(10,2)", ColumnType.Number)]
    [InlineData("BLOB", null)]
    [InlineData("", null)]
    public void SqliteHint_DeclaredType_GivesTheColumnType(string declared, ColumnType? expected) =>
        Assert.Equal(expected, Engines.Sqlite.ColumnTypeOf(declared));
}
