using NeuRail.Core.Data;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Tests.Shared;

/// <summary>The table a text holds (R10.14): a JSON list of rows or a Markdown table, typed by its values, within a table's limits.</summary>
public sealed class TableTextTests
{
    [Fact]
    public void Parse_AJsonListOfObjects_GivesTypedColumnsInTheOrderOfTheKeys()
    {
        var table = TableText.Parse("""[{"department":"HR","people":3,"open":true},{"department":"IT","people":12.5,"open":false}]""", [], "Staff")!;

        Assert.Equal("Staff", table.Name);
        Assert.Equal([("department", ColumnType.Text), ("people", ColumnType.Number), ("open", ColumnType.YesNo)], table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(["HR", 3m, true], table.Rows[0]);
        Assert.Equal(["IT", 12.5m, false], table.Rows[1]);
    }

    [Theory]
    [InlineData("Here are the rows:\n```json\n[{\"a\":1}]\n```\nAnything else?")]
    [InlineData("  [ {\"a\": 1,}, ]  ")]
    public void Parse_AListInsideOtherText_IsFound(string text)
    {
        var table = TableText.Parse(text, [], "T")!;

        Assert.Equal(1m, Assert.Single(Assert.Single(table.Rows)));
    }

    [Fact]
    public void Parse_ColumnsWanted_AreKeptInTheirOrderAndAMissingValueIsEmpty()
    {
        var table = TableText.Parse("""[{"b":2,"A":"x","extra":9},{"a":"y"}]""", ["a", "b", "c"], "T")!;

        Assert.Equal(["a", "b", "c"], table.Columns.Select(column => column.Name));
        Assert.Equal(["x", 2m, null], table.Rows[0]);
        Assert.Equal(["y", null, null], table.Rows[1]);
    }

    [Fact]
    public void Parse_AColumnOfMixedValues_IsTextAndANestedValueIsItsJson()
    {
        var table = TableText.Parse("""[{"v":1,"w":{"k":1}},{"v":"two","w":null}]""", [], "T")!;

        Assert.All(table.Columns, column => Assert.Equal(ColumnType.Text, column.Type));
        Assert.Equal(["1", "{\"k\":1}"], table.Rows[0]);
        Assert.Equal(["two", null], table.Rows[1]);
    }

    [Fact]
    public void Parse_AMarkdownTable_ReadsNumbersAndLeavesAnEmptyCellEmpty()
    {
        const string text = "Totals:\n\n| Department | Total |\n|---|---:|\n| HR | 1,200.50 |\n| IT |  |\n\nThat is all.";

        var table = TableText.Parse(text, [], "T")!;

        Assert.Equal([("Department", ColumnType.Text), ("Total", ColumnType.Number)], table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal(["HR", 1200.50m], table.Rows[0]);
        Assert.Equal(["IT", null], table.Rows[1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("There is no table here.")]
    [InlineData("[1, 2, 3]")]
    [InlineData("[]")]
    [InlineData("[{\"a\":1}, 2]")]
    [InlineData("[{ not json ]")]
    [InlineData("| a | a |\n|---|---|\n| 1 | 2 |")]
    [InlineData("|---|---|\n| 1 | 2 |")]
    public void Parse_TextWithoutATable_GivesNone(string? text) => Assert.Null(TableText.Parse(text, [], "T"));

    [Fact]
    public void Parse_MoreThanATableHolds_IsCutToItsLimits()
    {
        var rows = string.Join(",", Enumerable.Range(0, TableLimits.MaxRows + 5).Select(index => $"{{\"n\":{index},\"t\":\"{new string('x', index == 0 ? TableLimits.MaxCellLength + 10 : 1)}\"}}"));

        var table = TableText.Parse($"[{rows}]", [], "T")!;

        Assert.Equal(TableLimits.MaxRows, table.Rows.Count);
        Assert.Equal(TableLimits.MaxCellLength, ((string)table.Rows[0][1]!).Length);
    }

    [Fact]
    public void ColumnsAndForm_AListOfNames_IsTrimmedWithoutRepeatsAndSaidToTheModel()
    {
        var columns = TableText.Columns(" department, people ,Department,, ");

        Assert.Equal(["department", "people"], columns);
        Assert.Contains("exactly these: \"department\", \"people\"", TableText.Form(columns), StringComparison.Ordinal);
        Assert.DoesNotContain("exactly these", TableText.Form([]), StringComparison.Ordinal);
        Assert.Empty(TableText.Columns(null));
    }

    [Fact]
    public void Parse_ANameWrittenTwiceInARow_KeepsItsFirstValue()
    {
        // A model's slip, which was an ArgumentException and so a failure nobody could act on.
        var table = TableText.Parse("""[{"Name":"Ada","name":"Bob","n":1}]""", [], "T")!;

        Assert.Equal(["Name", "n"], table.Columns.Select(column => column.Name));
        Assert.Equal(["Ada", 1m], table.Rows[0]);
    }
}
