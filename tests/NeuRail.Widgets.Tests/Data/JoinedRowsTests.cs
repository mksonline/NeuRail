using System.Diagnostics;
using NeuRail.Core.Data;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>The joined table (R6.13): one row per thing whatever the links find, and no column shown more than its read allows.</summary>
public sealed class JoinedRowsTests
{
    private static readonly JoinPlan Plan = JoinPlan.Of(JoinPlanTests.Read(JoinPlanTests.Hr), null, "Employee");

    private static Table Of(string name, string columns, params object?[][] rows) => Labelled(name, [.. columns.Split(',').Select<string, (string, Sensitivity?)>(column => (column, null))], rows);

    private static Table Labelled(string name, (string Name, Sensitivity? Label)[] columns, params object?[][] rows) => new(
        name,
        [.. columns.Select((column, c) => new TableColumn(column.Name, rows.Select(row => Table.TypeOf(row[c])).FirstOrDefault(type => type is not null) ?? ColumnType.Text) { Sensitivity = column.Label })],
        rows);

    // As the reads give them: a database's columns in the order the ontology confirms them.
    internal static Dictionary<string, Table> Tables() => new(StringComparer.Ordinal)
    {
        ["Employee"] = Of("Employee", "EmpID,name,DeptID,MgrID", [101m, "Elena", 1m, null], [102m, "Priya", 1m, 101m], [103m, "Tom", 9m, 101m]),
        ["Department"] = Of("Department", "id,name,LocCode", [1m, "Sales", "OSL"], [2m, "Pay", "ROM"]),
        ["Location"] = Of("Location", "city,code", ["Oslo", "OSL"], ["Rome", "ROM"]),
        ["Photo"] = Of("Photo", "name,link", ["101", "$store:HR/photos/101.jpg"], ["102", "$store:HR/photos/102.jpg"]),
    };

    private static object?[] Column(Table table, string name) => [.. table.Rows.Select(row => row[table.IndexOf(name)])];

    private static Sensitivity? Label(Table table, string name) => table.Columns[table.IndexOf(name)].Sensitivity;

    [Fact]
    public void Join_AcrossSources_FollowsEachLink()
    {
        var joined = JoinedRows.Join(Plan, Tables());

        Assert.Equal(
            ["EmpID", "name", "department_id", "department_name", "manager_EmpID", "manager_name", "photo", "department_location_code", "department_location_city"],
            joined.Table.Columns.Select(column => column.Name));
        Assert.Equal([101m, "Elena", 1m, "Sales", null, null, "$store:HR/photos/101.jpg", "OSL", "Oslo"], joined.Table.Rows[0]);
        Assert.Equal([102m, "Priya", 1m, "Sales", 101m, "Elena", "$store:HR/photos/102.jpg", "OSL", "Oslo"], joined.Table.Rows[1]);
        Assert.Equal([("department", 3, 2), ("manager", 2, 2), ("photo", 3, 2), ("department_location", 2, 2)], joined.Matches.Select(match => (match.Link.Prefix, match.Checked, match.Matched)));
        Assert.Empty(joined.Notes);
    }

    [Fact]
    public void Join_NoMatch_KeepsTheRow()
    {
        var joined = JoinedRows.Join(Plan, Tables()).Table;

        Assert.Equal(3, joined.Rows.Count);
        Assert.Equal([103m, "Tom", null, null, 101m, "Elena", null, null, null], joined.Rows[2]);
    }

    [Fact]
    public void Join_RepeatedId_PicksNone_AndSaysSo()
    {
        var tables = Tables();
        tables["Department"] = Of("Department", "id,name,LocCode", [1m, "Sales", "OSL"], [1m, "Secret", "ROM"]);

        var joined = JoinedRows.Join(Plan, tables);

        Assert.Equal([null, null, null], Column(joined.Table, "department_name"));
        Assert.Equal((3, 0, 2), (joined.Matches[0].Checked, joined.Matches[0].Matched, joined.Matches[0].Repeated));
        var note = Assert.Single(joined.Notes);
        Assert.Contains("2 Employee rows", note, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", note, StringComparison.Ordinal);
    }

    [Fact]
    public void Join_SameTextBeforeSameNumber()
    {
        var tables = Tables();
        tables["Employee"] = Of("Employee", "EmpID,name,DeptID,MgrID", ["007", "James", null, null], ["7", "Ana", null, null], ["7.0", "Bo", null, null], ["8", "Cy", null, null], [" 9 ", "Di", null, null]);
        tables["Photo"] = Of("Photo", "name,link", ["007", "a"], ["7", "b"], ["8.0", "c"], ["9", "d"]);

        // 7.0 is written like neither, and both 007 and 7 are that number.
        Assert.Equal(["a", "b", null, "c", "d"], Column(JoinedRows.Join(Plan, tables).Table, "photo"));
    }

    [Fact]
    public void Join_ConfidentialKey_MasksBothSidesAndTheFileLink()
    {
        var tables = Tables();
        tables["Employee"] = Labelled("Employee", [("EmpID", Sensitivity.Confidential), ("name", Sensitivity.Internal), ("DeptID", Sensitivity.Confidential), ("MgrID", null)], [101m, "Elena", 1m, null]);

        var joined = JoinedRows.Join(Plan, tables).Table;

        // The department's name and its city tell the department, which is the hidden DeptID: everything found
        // along a Confidential link is Confidential. So is the manager's name: it tells the manager's hidden EmpID.
        Assert.Equal(
            ["EmpID", "department_id", "department_location_city", "department_location_code", "department_name", "manager_EmpID", "manager_name", "photo"],
            joined.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Sensitivity.Internal, Label(joined, "name"));
    }

    [Fact]
    public void Join_ConfidentialOnTheFarSide_MasksTheRowsOwnKeyToo()
    {
        var tables = Tables();
        tables["Photo"] = Labelled("Photo", [("name", Sensitivity.Confidential), ("link", Sensitivity.Public)], ["101", "$store:HR/photos/101.jpg"]);

        var joined = JoinedRows.Join(Plan, tables).Table;

        Assert.Equal(Sensitivity.Confidential, Label(joined, "EmpID"));
        Assert.Equal(Sensitivity.Confidential, Label(joined, "photo"));
        Assert.Null(Label(joined, "name"));
    }

    [Theory]
    [InlineData("name", "name,file,link")]
    [InlineData("file", "name,file,link")]
    [InlineData("link", "link")]
    public void Join_RowsOfFiles_TheirPlaceIsMaskedWithTheirName(string confidential, string masked)
    {
        var plan = JoinPlan.Of(JoinPlanTests.Read(JoinPlanTests.Hr.Replace("Photo: { slots: [name, link]", "Photo: { slots: [name, file, link]", StringComparison.Ordinal) + "\n  file: {}"), null, "Photo");
        var tables = Tables();
        tables["Photo"] = Labelled("Photo", [.. new[] { "name", "file", "link" }.Select(column => (column, column == confidential ? Sensitivity.Confidential : (Sensitivity?)null))], ["101", "101.jpg", "$store:HR/photos/101.jpg"]);

        var joined = JoinedRows.Join(plan, tables).Table;

        Assert.Equal(masked, string.Join(',', joined.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name)));
    }

    [Fact]
    public void Join_AConfirmedColumnTheFileNoLongerHas_IsSaid()
    {
        var tables = Tables();
        tables["Location"] = Of("Location", "code", ["OSL"], ["ROM"]);

        var joined = JoinedRows.Join(Plan, tables);

        Assert.Equal(-1, joined.Table.IndexOf("department_location_city"));
        Assert.Contains("Location no longer has the column city", Assert.Single(joined.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void Join_OneKeyForTwoLinks_IsMaskedInBoth()
    {
        // The photo and the pay slip are both found by EmpID: hidden for one, it can't show through the other.
        var plan = JoinPlan.Of(JoinPlanTests.Read(JoinPlanTests.Hr.Replace("manager, photo]", "manager, photo, pay]", StringComparison.Ordinal)
            .Replace("classes:\n", "classes:\n  Pay: { slots: [who, amount], annotations: { neurail.source: hr, neurail.table: pay } }\n", StringComparison.Ordinal)
            + "\n  who: { identifier: true }\n  amount: {}\n  pay: { range: Pay, annotations: { neurail.column: EmpID } }"), null, "Employee");
        var tables = Tables();
        tables["Pay"] = Labelled("Pay", [("who", Sensitivity.Confidential), ("amount", null)], [101m, 5m]);

        var joined = JoinedRows.Join(plan, tables).Table;

        // The amount beside a name would tell whose pay row it is, which is what hiding "who" is for (DEC-175).
        Assert.Equal(["EmpID", "photo", "pay_who", "pay_amount"], joined.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name));
    }

    [Fact]
    public void Join_SameNameInTwoTables_KeepsValuesAndLabelsApart()
    {
        var tables = Tables();
        tables["Department"] = Labelled("Department", [("id", null), ("name", Sensitivity.Confidential), ("LocCode", null)], [1m, "Sales", "OSL"]);

        var joined = JoinedRows.Join(Plan, tables).Table;

        Assert.Null(Label(joined, "name"));
        Assert.Equal(Sensitivity.Confidential, Label(joined, "department_name"));
        Assert.Equal(("Elena", "Sales"), ((string)joined.Rows[0][joined.IndexOf("name")]!, (string)joined.Rows[0][joined.IndexOf("department_name")]!));
    }

    [Fact]
    public void Join_ColumnsRenamedByTheRead_AreFoundByTheirPlace()
    {
        // A database read calls "Unit Price" Unit_Price, and a second one Unit_Price_2: only its place says which it is.
        var plan = JoinPlan.Of(JoinPlanTests.Read("""
            name: P
            classes:
              Item: { slots: [id, was, now], annotations: { neurail.source: s, neurail.table: items } }
            slots:
              id: { identifier: true }
              was: { annotations: { neurail.column: Unit Price } }
              now: { annotations: { neurail.column: Unit_Price } }
            """), null, null);

        var joined = JoinedRows.Join(plan, new Dictionary<string, Table> { ["Item"] = Labelled("Item", [("id", null), ("Unit_Price", Sensitivity.Confidential), ("Unit_Price_2", null)], [1m, 5m, 6m]) }).Table;

        Assert.Equal([1m, 5m, 6m], joined.Rows[0]);
        Assert.Equal([null, Sensitivity.Confidential, null], joined.Columns.Select(column => column.Sensitivity));
        Assert.Equal(["id", "was", "now"], joined.Columns.Select(column => column.Name));
    }

    public static TheoryData<Sensitivity?, Sensitivity?> EveryPair()
    {
        var data = new TheoryData<Sensitivity?, Sensitivity?>();
        Sensitivity?[] labels = [null, Sensitivity.Public, Sensitivity.Internal, Sensitivity.Confidential];
        foreach (var own in labels)
        {
            foreach (var other in labels)
            {
                data.Add(own, other);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryPair))]
    public void Join_LabelNeverBelowItsRead(Sensitivity? own, Sensitivity? other)
    {
        var tables = Tables();
        tables["Employee"] = Labelled("Employee", [("EmpID", own), ("name", own), ("DeptID", own), ("MgrID", own)], [101m, "Elena", 1m, 101m]);
        tables["Department"] = Labelled("Department", [("id", other), ("name", other), ("LocCode", own)], [1m, "Sales", "OSL"]);
        tables["Location"] = Labelled("Location", [("city", own), ("code", other)], ["Oslo", "OSL"]);
        tables["Photo"] = Labelled("Photo", [("name", other), ("link", own)], ["101", "x"]);

        var joined = JoinedRows.Join(Plan, tables).Table;

        Assert.All(["EmpID", "photo"], name => Assert.Equal(Raised(own, other), Label(joined, name)));
        Assert.All(["department_id", "department_location_code"], name => Assert.Equal(Raised(other, own), Label(joined, name)));
        Assert.All(["name", "manager_EmpID", "manager_name"], name => Assert.Equal(own, Label(joined, name)));

        // What is found along a link with a Confidential side tells the link, so it is Confidential whatever its own label (DEC-175).
        var hidden = own == Sensitivity.Confidential || other == Sensitivity.Confidential;
        Assert.Equal(hidden ? Sensitivity.Confidential : other, Label(joined, "department_name"));
        Assert.Equal(hidden ? Sensitivity.Confidential : own, Label(joined, "department_location_city"));
    }

    // No label is the source's own, which Public would lower.
    private static Sensitivity? Raised(Sensitivity? from, Sensitivity? to) => to is Sensitivity.Internal or Sensitivity.Confidential && (from is null || from <= to) ? to : from;

    [Fact]
    public void Join_TargetCut_SaysSo()
    {
        var tables = Tables();
        tables["Department"] = new Table("Department", tables["Department"].Columns, tables["Department"].Rows) { Truncated = true, TotalRows = 40 };
        tables["Employee"] = new Table("Employee", tables["Employee"].Columns, tables["Employee"].Rows) { Truncated = true };

        var joined = JoinedRows.Join(Plan, tables);

        Assert.True(joined.Table.Truncated);
        Assert.Equal(2, joined.Notes.Count);
        Assert.Contains(joined.Notes, note => note.Contains("Department", StringComparison.Ordinal) && note.Contains("match", StringComparison.Ordinal));
        Assert.Contains($"Only {tables["Department"].Rows.Count} of 40 rows of Department were read, so a match may be missing.", joined.Notes);
        Assert.Contains(joined.Notes, note => note.Contains("Employee", StringComparison.Ordinal));
    }

    [Fact]
    public void Join_MoreThanAHundredColumns_SaysWhatIsLeftOut()
    {
        var names = Enumerable.Range(1, 60).Select(i => $"c{i}").ToList();
        var plan = JoinPlan.Of(JoinPlanTests.Read($$"""
            name: W
            classes:
              A: { slots: [id, {{string.Join(", ", names)}}, b], annotations: { neurail.source: s, neurail.table: a } }
              B: { slots: [id, {{string.Join(", ", names)}}], annotations: { neurail.source: s, neurail.table: b } }
            slots:
              id: { identifier: true }
              b: { range: B, annotations: { neurail.column: b_id } }
            {{string.Join('\n', names.Select(name => $"  {name}: {{}}"))}}
            """), null, null);
        var row = new object?[] { 1m }.Concat(names.Select(_ => (object?)"x")).ToArray();

        var joined = JoinedRows.Join(plan, new Dictionary<string, Table>
        {
            ["A"] = Of("A", $"id,{string.Join(',', names)},b_id", [.. row, 1m]),
            ["B"] = Of("B", $"id,{string.Join(',', names)}", row),
        });

        Assert.Equal(TableLimits.MaxColumns, joined.Table.Columns.Count);
        Assert.Contains("22 columns of b", Assert.Single(joined.Notes), StringComparison.Ordinal);
    }

    [Fact]
    public void Join_NamesThatCollide_GetANumber()
    {
        var plan = JoinPlan.Of(JoinPlanTests.Read("""
            name: C
            classes:
              A: { slots: [id, b_name, b], annotations: { neurail.source: s, neurail.table: a } }
              B: { slots: [id, name], annotations: { neurail.source: s, neurail.table: b } }
            slots:
              id: { identifier: true }
              name: {}
              b_name: {}
              b: { range: B, annotations: { neurail.column: b_id } }
            """), null, null);

        var joined = JoinedRows.Join(plan, new Dictionary<string, Table> { ["A"] = Of("A", "id,b_name,b_id", [1m, "own", 2m]), ["B"] = Of("B", "id,name", [2m, "theirs"]) }).Table;

        Assert.Equal(["id", "b_name", "b_id", "b_name_2"], joined.Columns.Select(column => column.Name));
        Assert.Equal([1m, "own", 2m, "theirs"], joined.Rows[0]);
    }

    [Fact]
    public void Join_10000RowsBy5Links_StaysQuick()
    {
        var links = Enumerable.Range(1, 5).ToList();
        var plan = JoinPlan.Of(JoinPlanTests.Read($$"""
            name: Q
            classes:
              A: { slots: [id, {{string.Join(", ", links.Select(i => $"to{i}"))}}], annotations: { neurail.source: s, neurail.table: a } }
              B: { slots: [id, name], annotations: { neurail.source: s, neurail.table: b } }
            slots:
              id: { identifier: true }
              name: {}
            {{string.Join('\n', links.Select(i => $"  to{i}: {{ range: B, annotations: {{ neurail.column: k{i} }} }}"))}}
            """), null, null);
        var tables = new Dictionary<string, Table>
        {
            ["A"] = Of("A", "id,k1,k2,k3,k4,k5", [.. Enumerable.Range(0, TableLimits.MaxRows).Select(i => new object?[] { (decimal)i, (decimal)i, (decimal)i, (decimal)i, (decimal)i, (decimal)i })]),
            ["B"] = Of("B", "id,name", [.. Enumerable.Range(0, TableLimits.MaxRows).Select(i => new object?[] { (decimal)i, "x" })]),
        };

        var clock = Stopwatch.StartNew();
        var joined = JoinedRows.Join(plan, tables);

        Assert.All(joined.Matches, match => Assert.Equal(TableLimits.MaxRows, match.Matched));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"It took {clock.Elapsed}.");
    }
}
