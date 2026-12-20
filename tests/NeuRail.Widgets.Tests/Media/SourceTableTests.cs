using NeuRail.Widgets.Media.Shared;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Widgets.Media.Presentation;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>How Presentation finds a sheet's header block, columns and rows (spec "Reading workbooks"), and matches columns.</summary>
public sealed class SourceTableTests
{
    [Fact]
    public void Read_UnnamedAndDuplicateColumns_GetUniqueNames()
    {
        var sheet = Books.Sheet("S", [["Name", "Name", null, "  Very   long  "], ["a", "b", 1m, "x"]]);

        var table = SourceTable.Read(sheet, null);

        Assert.Equal(["Name", "Name (2)", "Column C", "Very long"], table.Headers);
    }

    [Fact]
    public void Read_MixedValues_MakeATextColumnAndKeepTheFirstNumberFormat()
    {
        var sheet = Books.Sheet("S", [["Mixed", "Amount", "When", "Done"], ["a", new Cell(1.5m, "0.0"), new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), true], [2m, 3m, null, false]]);

        var table = SourceTable.Read(sheet, null);

        Assert.Equal([ColumnType.Text, ColumnType.Number, ColumnType.Date, ColumnType.YesNo], table.Columns.Select(column => column.Type));
        Assert.Equal(["a", "2"], table.Rows.Select(row => row[0]));
        Assert.Equal("0.0", table.Columns[1].Format);
    }

    [Fact]
    public void Read_BlankRow_EndsTheTable()
    {
        var table = SourceTable.Read(Books.Sheet("S", [["A"], [1m], [], [2m]]), null);

        Assert.Single(table.Rows);
    }

    [Fact]
    public void Read_HeaderRowsStopAtThreeAndOnlyWhileMerged()
    {
        var sheet = Books.Sheet("S", [["Top", null], ["Mid", null], ["Low", null], ["Data", "x"], [1m, 2m]], "A1:B1", "A2:B2", "A3:B3", "A4:B4");

        var table = SourceTable.Read(sheet, null);

        Assert.Equal(["Top › Mid › Low", "Top › Mid › Low (2)"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
    }

    [Fact]
    public void Read_Area_ReadsOnlyInsideIt()
    {
        var sheet = Books.Sheet("S", [["Title"], [], ["A", "B", "C"], [1m, 2m, 3m]]);

        var table = SourceTable.Read(sheet, new CellArea(2, 1, 3, 2));

        Assert.Equal(["B", "C"], table.Headers);
        Assert.Equal(new object?[] { 2m, 3m }, table.Rows[0]);
    }

    [Fact]
    public void Read_EmptySheet_HasNoColumns() => Assert.Empty(SourceTable.Read(Books.Sheet("S", []), null).Columns);

    [Theory]
    [InlineData("Margin %", null, true)]
    [InlineData("Win rate", null, true)]
    [InlineData("Average deal", null, true)]
    [InlineData("Revenue", "0%", true)]
    [InlineData("Revenue", "$#,##0", false)]
    [InlineData("Separated", null, false)]
    public void IsRate_ByNameOrFormat(string name, string? format, bool rate) =>
        Assert.Equal(rate, new SourceColumn(name, ColumnType.Number, format, 0).IsRate);

    [Theory]
    [InlineData("Quarter", 0, "Exact")]
    [InlineData("quarter", 0, "Insensitive")]
    [InlineData("revenue > actual", 2, "Insensitive")]
    [InlineData("Region", 1, "Closest")]
    [InlineData("Actual", 2, "Closest")]
    [InlineData("Revenue › Actul", -1, "None")]
    public void Find_ExactThenInsensitiveThenWordContainment(string wanted, int index, string kind)
    {
        var match = ColumnMatcher.Find(wanted, ["Quarter", "Region Name", "Revenue › Actual", "Revenue › Target"]);

        Assert.Equal((index, kind), (match.Index, match.Kind.ToString()));
    }

    [Fact]
    public void Find_SeveralCandidates_KeepsTheOthersAsAlternatives()
    {
        var match = ColumnMatcher.Find("Revenue", ["Quarter", "Revenue › Actual", "Revenue › Target"]);

        Assert.Equal(1, match.Index);
        Assert.Equal("Revenue › Target", Assert.Single(match.Alternatives).Name);
    }

    [Theory]
    [InlineData("Revenue › Actul", "Revenue › Actual")]
    [InlineData("Qarter", "Quarter")]
    [InlineData("Headcount", null)]
    public void Suggest_ClosestBySpelling(string wanted, string? suggestion) =>
        Assert.Equal(suggestion, ColumnMatcher.Suggest(wanted, ["Quarter", "Revenue › Actual"]));

    [Fact]
    public void Findings_SameIssueTwiceOrPastTheCap_IsKeptOnce()
    {
        var findings = new DeckFindings([]);
        for (var i = 0; i < DeckFindings.MaxPerCode + 5; i++)
        {
            findings.Warning(1, IssueCodes.ColumnFuzzy, $"w{i}", "r");
            findings.Warning(1, IssueCodes.ColumnFuzzy, $"w{i}", "r");
        }

        findings.Info(2, IssueCodes.NotesGenerated, "i", "r");

        Assert.Equal(DeckFindings.MaxPerCode + 1, findings.Issues.Count);
        Assert.False(findings.HasErrors);
    }
}
