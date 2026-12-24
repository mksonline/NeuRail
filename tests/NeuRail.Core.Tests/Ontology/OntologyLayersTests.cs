using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>What people said on a source fills in where a named ontology is silent (R6.12), and never lowers what it states.</summary>
public sealed class OntologyLayersTests
{
    private const string Lowered = "neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: only test data }";

    private static OntologyDocument Read(string classes) =>
        OntologySerializer.Read($"id: https://neurail.local/onto/t\nname: t\n{classes.ReplaceLineEndings("\n")}").Document!;

    // A thing on a table whose details are its own: "name: { … }" each.
    private static string Thing(string name, string table, string source, string more, params string[] details) =>
        $"  {name}:\n    annotations: {{ neurail.source: \"{source}\", neurail.table: \"{table}\" }}\n{(more.Length > 0 ? $"    {more}\n" : "")}    slot_usage:\n"
        + string.Concat(details.Select(detail => $"      {detail}\n"))
        + $"    slots: [{string.Join(", ", details.Select(detail => detail.Split(':')[0]))}]\n";

    private static OntologyDocument Of(params string[] things) => Read("classes:\n" + string.Concat(things));

    private static OntologyDocument Map(params string[] details) => Of(Thing("Employee", "dbo.staff", "hr", "", details));

    private static OntologyDocument Source(string more, params string[] details) => Of(Thing("Staff", "dbo.staff", "hr", more, details));

    private static OntologySlot Laid(OntologyDocument map, OntologyDocument source, string detail = "contact") => OntologyLayers.Over(map, source).SlotOf("Employee", detail)!;

    [Fact]
    public void Over_NoEdits_IsTheSameObject()
    {
        var map = Map("contact: { range: string }");

        Assert.Same(map, OntologyLayers.Over(map, OntologyDocument.Empty));
        Assert.Same(map, OntologyLayers.Over(map, Of(Thing("Pay", "dbo.pay", "hr", "description: Pay", "contact: { description: Who }"))));
        Assert.Same(map, OntologyLayers.Over(map, Of(Thing("Staff", "dbo.staff", "crm", "description: People", "contact: { description: Who }"))));
        Assert.Same(map, OntologyLayers.Over(map, Source("", "contact: { annotations: { neurail.status: confirmed } }")));
    }

    [Fact]
    public void Over_MapSaysNothing_TakesTheWords()
    {
        var laid = OntologyLayers.Over(
            Map("contact: { range: string }"),
            Source("description: The people we pay\n    aliases: [crew]", "contact: { description: How to reach them, aliases: [reach] }"));

        Assert.Equal("The people we pay", laid.Classes["Employee"].Description);
        Assert.Equal(["crew"], laid.Classes["Employee"].Aliases);
        Assert.Equal("How to reach them", laid.SlotOf("Employee", "contact")!.Description);
        Assert.Equal(["reach"], laid.SlotOf("Employee", "contact")!.Aliases);
        Assert.Equal("string", laid.SlotOf("Employee", "contact")!.Range);
    }

    [Fact]
    public void Over_MapSaysSomething_KeepsItsWords()
    {
        var map = Of(Thing("Employee", "dbo.staff", "hr", "description: Ours\n    aliases: [worker]", "contact: { description: Ours too, aliases: [mail] }"));

        Assert.Same(map, OntologyLayers.Over(map, Source("description: Theirs\n    aliases: [crew]", "contact: { description: Theirs, aliases: [reach] }")));
    }

    [Fact]
    public void Over_NamedOnTheSource_KeepsTheMapsNames()
    {
        var map = Map("contact: { range: string }");

        Assert.Same(map, OntologyLayers.Over(map, Source("", "reach: { annotations: { neurail.column: contact } }")));
    }

    [Theory]
    [InlineData("contact: { range: string }")]
    [InlineData("contact: { annotations: { neurail.status: confirmed } }")]
    public void Over_DetailTurnedOff_IsADraft(string detail)
    {
        var laid = OntologyLayers.Over(Map(detail, "name: { range: string }"), Source("", "reach: { annotations: { neurail.column: CONTACT, neurail.status: draft } }"));

        Assert.False(laid.IsConfirmed("Employee", "contact"));
        Assert.True(laid.IsConfirmed("Employee", "name"));
        Assert.True(laid.IsConfirmed("Employee"));
    }

    [Theory]
    [InlineData("contact: { range: string }")]
    [InlineData("contact: { annotations: { neurail.sensitivity: public } }")]
    [InlineData("contact: { annotations: { " + Lowered + " } }")]
    public void Over_ConfidentialOnTheSource_IsConfidential(string detail) =>
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("contact", Laid(Map(detail), Source("", "contact: { annotations: { neurail.sensitivity: confidential } }"))));

    [Fact]
    public void Over_LoweredOnTheSource_ShowsWithItsReason()
    {
        var slot = Laid(Map("email: { range: string }"), Source("", "email: { annotations: { " + Lowered + " } }"), "email");

        Assert.Equal(Sensitivity.Internal, OntologySensitivity.Of("email", slot));
        Assert.Equal("only test data", slot.Annotations[OntologyAnnotations.SensitivityOverride].Entries["reason"].Text);
    }

    [Theory]
    [InlineData("confidential")]
    [InlineData("secret")] // a label NeuRail doesn't know: the map did say something
    public void Over_LoweredOnTheSource_AndTheMapSaysOtherwise_KeepsTheMaps(string label)
    {
        var map = Map("email: { annotations: { neurail.sensitivity: " + label + " } }");

        Assert.Same(map, OntologyLayers.Over(map, Source("", "email: { annotations: { " + Lowered + " } }")));
    }

    [Theory]
    [InlineData("staff", "email")]
    [InlineData("DBO.STAFF", "email")]
    [InlineData("hr.staff", "email")]
    [InlineData("[dbo].[staff]", "email")]
    [InlineData("dbo.staff", "EMAIL")]
    public void Over_LoweredOnATableWrittenAnotherWay_StaysMasked(string table, string column)
    {
        var map = Map("email: { range: string }");

        Assert.Same(map, OntologyLayers.Over(map, Of(Thing("Staff", table, "hr", "", "mail: { annotations: { neurail.column: " + column + ", " + Lowered + " } }"))));
    }

    [Theory]
    [InlineData("staff")]
    [InlineData("DBO.STAFF")]
    [InlineData("hr.staff")]
    public void Over_ConfidentialOnATableWrittenAnotherWay_IsMasked(string table)
    {
        var source = Of(Thing("Staff", table, "HR", "", "who: { annotations: { neurail.column: CONTACT, neurail.sensitivity: confidential } }"));

        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("contact", Laid(Map("contact: { range: string }"), source)));
    }

    [Fact]
    public void Over_LoweredHereAndConfidentialOnATableThatMayBeThis_IsMasked()
    {
        var source = Of(
            Thing("Staff", "dbo.staff", "hr", "", "email: { annotations: { " + Lowered + " } }"),
            Thing("Staff2", "staff", "hr", "", "email: { annotations: { neurail.sensitivity: confidential } }"));

        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("email", Laid(Map("email: { range: string }"), source, "email")));
    }

    [Fact]
    public void Over_OtherSchema_IsNotTurnedOff()
    {
        var map = Map("contact: { range: string }");

        Assert.Same(map, OntologyLayers.Over(map, Of(Thing("Staff", "sales.staff", "hr", "", "contact: { annotations: { neurail.status: draft } }"))));
        // One that names no schema may be this one.
        Assert.False(OntologyLayers.Over(map, Of(Thing("Staff", "[STAFF]", "hr", "", "contact: { annotations: { neurail.status: draft } }"))).IsConfirmed("Employee", "contact"));
    }

    [Fact]
    public void Over_FileTurnedOff_IsFoundHoweverItsPathIsWritten()
    {
        const string off = "    annotations: { neurail.source: \"$store:Data\", neurail.table: \"/HR\\\\pay.csv\", neurail.status: draft }\n";
        var map = Of(Thing("Pay", "hr/pay.csv", "$store:Data", "", "amount: { range: decimal }"));

        Assert.False(OntologyLayers.Over(map, Read("classes:\n  Slip:\n" + off)).IsConfirmed("Pay"));
    }

    [Fact]
    public void Over_DetailOfTwoThings_ChangesOne()
    {
        var map = Read("""
            slots:
              contact: { range: string }
            classes:
              Employee: { slots: [contact], annotations: { neurail.source: hr, neurail.table: dbo.staff } }
              Customer: { slots: [contact], annotations: { neurail.source: hr, neurail.table: dbo.customers } }
            """);

        var laid = OntologyLayers.Over(map, Source("", "contact: { description: Who, annotations: { neurail.sensitivity: confidential, neurail.status: draft } }"));

        Assert.Equal(map.Slots, laid.Slots);
        Assert.Equal(map.Classes["Customer"], laid.Classes["Customer"]);
        Assert.False(laid.IsConfirmed("Employee", "contact"));
        Assert.True(laid.IsConfirmed("Customer", "contact"));
    }

    private const string Made = """
        slots:
          EmpID: { identifier: true }
          Designation: { identifier: true }
          works_as: { range: Designation, annotations: { neurail.column: Designation, neurail.status: confirmed } }
        classes:
          Employee: { slots: [EmpID, works_as], annotations: { neurail.source: hr, neurail.table: dbo.staff } }
          Designation: { slots: [Designation], annotations: { neurail.source: hr, neurail.table: dbo.staff, neurail.values_of: Designation } }
        """;

    [Fact]
    public void Over_TableTurnedOff_TurnsOffAThingMadeFromItsColumn()
    {
        var laid = OntologyLayers.Over(Read(Made), Read("classes:\n  Staff: { description: People, annotations: { neurail.source: hr, neurail.table: dbo.staff, neurail.status: draft } }"));

        Assert.False(laid.IsConfirmed("Employee"));
        Assert.False(laid.IsConfirmed("Designation"));
        // What the table is isn't what one of its values is.
        Assert.Equal("People", laid.Classes["Employee"].Description);
        Assert.Null(laid.Classes["Designation"].Description);
    }

    [Fact]
    public void Over_LinkOnATurnedOffColumn_IsADraft()
    {
        var laid = OntologyLayers.Over(Read(Made), Source("", "Designation: { description: The job, aliases: [role], annotations: { neurail.status: draft, neurail.sensitivity: confidential } }"));

        Assert.False(laid.IsConfirmed("Employee", "works_as"));
        Assert.False(laid.IsConfirmed("Designation"));
        Assert.True(laid.IsConfirmed("Employee", "EmpID"));
        // The column's words are about its values, not about the link that reads it; its tag is about both.
        Assert.Null(laid.SlotOf("Employee", "works_as")!.Description);
        Assert.Empty(laid.SlotOf("Employee", "works_as")!.Aliases);
        Assert.Equal(Sensitivity.Confidential, OntologySensitivity.Of("works_as", laid.SlotOf("Employee", "works_as")!));
    }

    [Fact]
    public void Over_ThingWithNoTable_IsLeftAlone()
    {
        var map = Read("classes:\n  Idea: { slots: [contact] }\nslots:\n  contact: { range: string }");

        Assert.Same(map, OntologyLayers.Over(map, Source("description: People", "contact: { annotations: { neurail.sensitivity: confidential } }")));
    }
}
