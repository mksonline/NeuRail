using NeuRail.Core.Data;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>The join for a Hub (R10.16): a row whose link finds several rows is given once for each, and a cut is said with both numbers.</summary>
public sealed class JoinedRowsExpandTests
{
    private static readonly JoinPlan Plan = JoinPlan.Of(JoinPlanTests.Read(JoinPlanTests.Hr), null, "Employee");

    private static Table Of(string name, string columns, params object?[][] rows) => new(
        name,
        [.. columns.Split(',').Select((column, c) => new TableColumn(column, rows.Select(row => Table.TypeOf(row[c])).FirstOrDefault(type => type is not null) ?? ColumnType.Text))],
        rows);

    private static object?[] Column(Table table, string name) => [.. table.Rows.Select(row => row[table.IndexOf(name)])];

    [Fact]
    public void Join_NothingRepeated_IsTheSameWithOrWithoutExpand()
    {
        var plain = JoinedRows.Join(Plan, JoinedRowsTests.Tables());
        var expanded = JoinedRows.Join(Plan, JoinedRowsTests.Tables(), expand: true);

        Assert.Equal(plain.Table.Rows.Select(row => row.ToArray()), expanded.Table.Rows.Select(row => row.ToArray()));
        Assert.Equal(("Employee", false), (expanded.Root, expanded.Table.Truncated));
        Assert.Equal(["Employee", "Department", "Photo", "Location"], expanded.Things);
        Assert.Empty(expanded.Notes);
    }

    [Fact]
    public void Join_SeveralRowsOnOneSide_GivesOneRowEach()
    {
        var tables = JoinedRowsTests.Tables();
        tables["Department"] = Of("Department", "id,name,LocCode", [1m, "Sales", "OSL"], [1m, "Sales North", "ROM"], [2m, "Pay", "ROM"]);

        var joined = JoinedRows.Join(Plan, tables, expand: true);

        // Elena and Priya are in department 1, which has two rows; Tom's department isn't there, and he stays.
        Assert.Equal([101m, 101m, 102m, 102m, 103m], Column(joined.Table, "EmpID"));
        Assert.Equal(["Sales", "Sales North", "Sales", "Sales North", null], Column(joined.Table, "department_name"));

        // What the other links found stands beside each of the rows: the manager, the photo, and each department's own location.
        Assert.Equal([null, null, "Elena", "Elena", "Elena"], Column(joined.Table, "manager_name"));
        Assert.Equal(["$store:HR/photos/101.jpg", "$store:HR/photos/101.jpg", "$store:HR/photos/102.jpg", "$store:HR/photos/102.jpg", null], Column(joined.Table, "photo"));
        Assert.Equal(["Oslo", "Rome", "Oslo", "Rome", null], Column(joined.Table, "department_location_city"));
        Assert.False(joined.Table.Truncated);

        // The join says so: sum(EmpID) over these rows would count Elena and Priya twice.
        Assert.Equal(
            "2 Employee rows have a department that several Department rows share, so each is here once for every one of them: a total of Employee's own columns counts it more than once.",
            Assert.Single(joined.Notes));
    }

    [Fact]
    public void Join_SeveralRowsAtALaterLink_RepeatsWhatWasFoundBefore()
    {
        var tables = JoinedRowsTests.Tables();
        tables["Location"] = Of("Location", "city,code", ["Oslo", "OSL"], ["Oslo Havn", "OSL"], ["Rome", "ROM"]);

        var joined = JoinedRows.Join(Plan, tables, expand: true);

        Assert.Equal(["Elena", "Elena", "Priya", "Priya", "Tom"], Column(joined.Table, "name"));
        Assert.Equal(["Sales", "Sales", "Sales", "Sales", null], Column(joined.Table, "department_name"));
        Assert.Equal(["Oslo", "Oslo Havn", "Oslo", "Oslo Havn", null], Column(joined.Table, "department_location_city"));
    }

    [Fact]
    public void Join_SeveralRowsWithTheSameNumberWrittenAnotherWay_AreAllFound()
    {
        var tables = JoinedRowsTests.Tables();
        tables["Department"] = Of("Department", "id,name,LocCode", ["1.0", "Sales", "OSL"], ["01", "Sales North", "ROM"]);

        var joined = JoinedRows.Join(Plan, tables, expand: true);

        Assert.Equal(["Sales", "Sales North", "Sales", "Sales North", null], Column(joined.Table, "department_name"));
    }

    [Fact]
    public void Join_SeveralRowsAlongAConfidentialLink_GivesNoRowEachAndNoCount()
    {
        // How many departments share Elena's hidden DeptID says something of it: no row for each, and no number.
        var tables = JoinedRowsTests.Tables();
        var employee = tables["Employee"];
        tables["Employee"] = new(employee.Name, [.. employee.Columns.Select(column => column.Name == "DeptID" ? column with { Sensitivity = Sensitivity.Confidential } : column)], employee.Rows);
        tables["Department"] = Of("Department", "id,name,LocCode", [1m, "Sales", "OSL"], [1m, "Sales North", "ROM"], [2m, "Pay", "ROM"]);

        var joined = JoinedRows.Join(Plan, tables, expand: true);

        Assert.Equal([101m, 102m, 103m], Column(joined.Table, "EmpID"));
        Assert.Equal([null, null, null], Column(joined.Table, "department_name"));
        Assert.Equal("Some Employee rows have a department whose ID more than one Department has, so none was picked.", Assert.Single(joined.Notes));
        Assert.Equal(Sensitivity.Confidential, joined.Table.Columns[joined.Table.IndexOf("department_name")].Sensitivity);
    }

    [Fact]
    public void Join_MoreRowsThanATableHolds_IsCutAndSaysBothNumbers()
    {
        var tables = JoinedRowsTests.Tables();
        tables["Department"] = Of("Department", "id,name,LocCode", [.. Enumerable.Range(0, 6_000).Select(n => new object?[] { 1m, $"Team {n}", "OSL" })]);

        var joined = JoinedRows.Join(Plan, tables, expand: true);

        // Elena and Priya would each have 6,000 rows, and Tom one.
        Assert.Equal(TableLimits.MaxRows, joined.Table.Rows.Count);
        Assert.Equal((true, 12_001L), (joined.Table.Truncated, joined.Table.TotalRows));
        Assert.Equal("10,000 of 12,001 rows", joined.Table.Cut);
        Assert.Equal(2, joined.Notes.Count);
        Assert.StartsWith("2 Employee rows have a department that several Department rows share", joined.Notes[0], StringComparison.Ordinal);
        Assert.Equal("Only 10,000 of 12,001 rows are here: a table holds 10,000 rows, and Employee's department finds several Department rows for one row.", joined.Notes[1]);
    }
}
