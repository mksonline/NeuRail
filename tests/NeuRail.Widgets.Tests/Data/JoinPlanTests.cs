using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>What a joined table is made of (R6.13): the thing its rows are of, and the confirmed links followed from it.</summary>
public sealed class JoinPlanTests
{
    internal const string Hr = """
        name: Hr
        classes:
          Department: { slots: [id, name, location], annotations: { neurail.source: hr, neurail.table: departments } }
          Employee: { slots: [EmpID, name, department, manager, photo], annotations: { neurail.source: hr, neurail.table: employees } }
          Location: { slots: [code, city], annotations: { neurail.source: "$store:HR", neurail.table: locations.csv } }
          Photo: { slots: [name, link], annotations: { neurail.source: "$store:HR", neurail.table: photos/ } }
        slots:
          EmpID: { identifier: true, range: integer }
          id: { identifier: true, range: integer }
          code: { identifier: true }
          name: {}
          city: {}
          link: {}
          department: { range: Department, annotations: { neurail.column: DeptID } }
          location: { range: Location, annotations: { neurail.column: LocCode } }
          manager: { range: Employee, annotations: { neurail.column: MgrID } }
          photo: { range: Photo, annotations: { neurail.column: EmpID } }
        """;

    internal static OntologyDocument Read(string yaml)
    {
        var document = OntologySerializer.Read(yaml.ReplaceLineEndings("\n"), OntologyFormat.Yaml).Document!;
        return document.Classes.Find("Photo") is not { } photo ? document : document with
        {
            // A file's name is its ID, though the same word is an employee's plain detail.
            Classes = document.Classes.SetItem("Photo", photo with { SlotUsage = OntologyMap.Of(("name", new OntologySlot { Identifier = true })) }),
        };
    }

    private static IEnumerable<string> Links(JoinPlan plan) => plan.Links.Select(link => link.Prefix);

    [Fact]
    public void Of_NoRowsNamed_TakesTheThingThatReachesMost()
    {
        var plan = JoinPlan.Of(Read(Hr), null, null);

        Assert.Equal("Employee", plan.Root);
        Assert.Equal(["department", "manager", "photo", "department_location"], Links(plan));
        Assert.Equal(["Employee", "Department", "Photo", "Location"], plan.Things.Keys);
        Assert.All(plan.Things.Values, thing => Assert.Equal(("Hr", TableLimits.MaxRows, thing.Name), (thing.Query.Ontology, thing.Query.MaxRows, thing.Query.Thing)));
        Assert.Empty(plan.LeftOut);
    }

    [Fact]
    public void Of_RowsNamed_StartsThere()
    {
        var plan = JoinPlan.Of(Read(Hr), null, " department ");

        Assert.Equal("Department", plan.Root);
        Assert.Equal(["location"], Links(plan));
    }

    [Fact]
    public void Of_ATie_TakesTheFirst()
    {
        var plan = JoinPlan.Of(Read(Hr.Replace("slots: [EmpID, name, department, manager, photo]", "slots: [EmpID, name]", StringComparison.Ordinal).Replace("slots: [id, name, location]", "slots: [id, name]", StringComparison.Ordinal)), null, null);

        Assert.Equal("Department", plan.Root);
        Assert.Empty(plan.Links);
    }

    [Theory]
    [InlineData("neurail.column: DeptID }", "neurail.column: DeptID, neurail.status: draft }", null)]
    [InlineData("neurail.table: departments }", "neurail.table: departments, neurail.status: draft }", null)]
    [InlineData("department: { range: Department,", "department: { range: Department, multivalued: true,", "department")]
    [InlineData("id: { identifier: true, range: integer }", "id: { range: integer }", "Department")]
    [InlineData("neurail.table: departments }", "neurail.table: departments.pdf, neurail.source: \"$store:HR\" }", "Department")]
    public void Of_ALinkThatCantBeFollowed_IsLeftOut(string was, string now, string? said)
    {
        var plan = JoinPlan.Of(Read(Hr.Replace(was, now, StringComparison.Ordinal).Replace("neurail.source: hr, neurail.table: departments.pdf, ", "neurail.table: departments.pdf, ", StringComparison.Ordinal)), null, "Employee");

        Assert.Equal(["manager", "photo"], Links(plan));
        // A draft was never confirmed, so there is nothing to say; anything else is said.
        if (said is null)
        {
            Assert.Empty(plan.LeftOut);
        }
        else
        {
            Assert.Contains(said, Assert.Single(plan.LeftOut), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Of_MadeFromAColumn_IsLeftOut_AndTheRowKeepsItsValue()
    {
        var plan = JoinPlan.Of(Read("""
            name: Hr
            classes:
              Employee: { slots: [EmpID, works_as], annotations: { neurail.source: hr, neurail.table: employees } }
              Designation: { slots: [title], annotations: { neurail.source: hr, neurail.table: employees, neurail.values_of: Designation } }
            slots:
              EmpID: { identifier: true }
              title: { identifier: true, annotations: { neurail.column: Designation } }
              works_as: { range: Designation, annotations: { neurail.column: Designation } }
            """), null, null);

        Assert.Equal("Employee", plan.Root);
        Assert.Empty(plan.Links);
        Assert.Empty(plan.LeftOut);
        Assert.Equal(["EmpID", "works_as"], plan.Things["Employee"].Details.Select(detail => detail.Name));
    }

    [Fact]
    public void Of_Loop_Ends()
    {
        var plan = JoinPlan.Of(Read("""
            name: L
            classes:
              A: { slots: [id, b], annotations: { neurail.source: s, neurail.table: a } }
              B: { slots: [id, c], annotations: { neurail.source: s, neurail.table: b } }
              C: { slots: [id, a], annotations: { neurail.source: s, neurail.table: c } }
            slots:
              id: { identifier: true }
              a: { range: A, annotations: { neurail.column: a_id } }
              b: { range: B, annotations: { neurail.column: b_id } }
              c: { range: C, annotations: { neurail.column: c_id } }
            """), null, null);

        Assert.Equal("A", plan.Root);
        Assert.Equal(["b", "b_c"], Links(plan));
    }

    [Fact]
    public void Of_LinkToItself_IsFollowedOnce()
    {
        var plan = JoinPlan.Of(Read(Hr), null, "Employee");

        var manager = Assert.Single(plan.Links, link => link.Prefix == "manager");
        Assert.Equal(("Employee", "Employee", "MgrID"), (manager.From.Name, manager.To.Name, manager.Column));
        Assert.DoesNotContain(plan.Links, link => link.Prefix.StartsWith("manager_", StringComparison.Ordinal));
    }

    [Fact]
    public void Of_TwoLinksToOneThing_JoinsBoth()
    {
        var plan = JoinPlan.Of(Read(Hr.Replace("manager, photo]", "manager, photo, paid_by]", StringComparison.Ordinal) + "\n  paid_by: { range: Department, annotations: { neurail.column: PayDept } }"), null, "Employee");

        Assert.Equal(["department", "manager", "photo", "paid_by", "department_location", "paid_by_location"], Links(plan));
        Assert.Equal(4, plan.Things.Count);
    }

    [Fact]
    public void Of_SourceNotLinked_SaysSo()
    {
        var plan = JoinPlan.Of(Read(Hr), [new TableSource("HR", "employees", "Another"), new TableSource("hr", "Departments")], null);

        Assert.Equal("Employee", plan.Root);
        Assert.Equal(["department", "manager"], Links(plan));
        Assert.Contains(plan.LeftOut, reason => reason.Contains("Photo", StringComparison.Ordinal) && reason.Contains("$store:HR", StringComparison.Ordinal));
        Assert.Equal("Hr", plan.Things["Employee"].Query.Ontology);
    }

    // R9.1: a link is followed only to a table that is linked itself, though it is on the same connection.
    [Fact]
    public void Of_AnotherTableOfALinkedSource_IsNotRead()
    {
        var plan = JoinPlan.Of(Read(Hr), [new TableSource("hr", "employees")], null);

        Assert.Equal(["Employee"], plan.Things.Keys);
        Assert.Equal(["manager"], Links(plan));
        Assert.Contains("Department: its table departments in hr isn't linked", plan.LeftOut);
    }

    [Fact]
    public void Of_OnlyASelectLinked_HasNothingToJoin()
    {
        var failure = Assert.Throws<WidgetException>(() => JoinPlan.Of(Read(Hr), [new TableSource("hr") { Query = new QueryText("SELECT * FROM employees") }], null));

        Assert.StartsWith("The map has no confirmed thing whose data can be read", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_MoreLinksThanTheCap_SaysSo()
    {
        var many = Enumerable.Range(1, 25).Select(i => $"to{i}").ToList();
        var plan = JoinPlan.Of(Read($$"""
            name: M
            classes:
              A: { slots: [id, {{string.Join(", ", many)}}], annotations: { neurail.source: s, neurail.table: a } }
              B: { slots: [id], annotations: { neurail.source: s, neurail.table: b } }
            slots:
              id: { identifier: true }
            {{string.Join('\n', many.Select(link => $"  {link}: {{ range: B, annotations: {{ neurail.column: {link} }} }}"))}}
            """), null, null);

        Assert.Equal(JoinPlan.MaxLinks, plan.Links.Count);
        Assert.Contains("20", Assert.Single(plan.LeftOut), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Invoice")]
    [InlineData("Designation")]
    public void Of_UnknownRows_NamesTheThings(string rowsOf)
    {
        var error = Assert.Throws<WidgetException>(() => JoinPlan.Of(Read(Hr), null, rowsOf));

        Assert.Contains(rowsOf, error.Message, StringComparison.Ordinal);
        Assert.Contains("Employee", error.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Of_NothingConfirmed_SaysWhatToDo() =>
        Assert.Contains("Confirm", Assert.Throws<WidgetException>(() => JoinPlan.Of(new OntologyDocument { Name = "Empty" }, null, null)).Recommendation, StringComparison.Ordinal);
}
