using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>The ontology model's parts: maps, values, confirmation, references, the data type and its text.</summary>
public sealed class OntologyModelTests
{
    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    [Fact]
    public void Map_KeepsOrderAndComparesByContent()
    {
        var map = OntologyMap.Of(("b", 1), ("a", 2));

        Assert.Equal(["b", "a"], map.Keys);
        Assert.Equal([1, 2], map.Values);
        Assert.Equal(2, map["a"]);
        Assert.Equal(0, map.Find("c"));
        Assert.Equal(OntologyMap.Of(("b", 1), ("a", 3)), map.SetItem("a", 3));
        Assert.Equal(["b", "a", "c"], map.SetItem("c", 4).Keys);
        Assert.Same(map, map.Remove("zz"));
        Assert.Equal(["a"], map.Remove("b").Keys);
        Assert.NotEqual(OntologyMap.Of(("a", 2), ("b", 1)), map);
        Assert.False(map.Equals(null));
        Assert.Equal(map.GetHashCode(), OntologyMap.Of(("b", 1), ("a", 2)).GetHashCode());
        Assert.Throws<KeyNotFoundException>(() => map["c"]);
        Assert.Throws<ArgumentException>(() => OntologyMap.Of(("a", 1), ("a", 2)));
        Assert.Equal(2, ((System.Collections.IEnumerable)map).Cast<object>().Count());
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("-12.5e+3", true)]
    [InlineData("01", false)]
    [InlineData("1.", false)]
    [InlineData("1e", false)]
    [InlineData("-", false)]
    [InlineData(".5", false)]
    [InlineData("0x1F", false)]
    public void Value_IsJsonNumber(string text, bool expected) => Assert.Equal(expected, OntologyValue.IsJsonNumber(text));

    [Fact]
    public void Value_KindsAndText()
    {
        Assert.Equal("null", OntologyValue.Null.ToString());
        Assert.Equal("[1 items]", OntologyValue.List([OntologyValue.Of(true)]).ToString());
        Assert.Equal("{0 entries}", OntologyValue.Map(OntologyMap<OntologyValue>.Empty).ToString());
        Assert.Equal("2.5", OntologyValue.Number(2.5m).ToString());
        Assert.Throws<ArgumentException>(() => OntologyValue.Number("abc"));
        Assert.True(OntologyValue.Of("x").Equals((object)OntologyValue.Of("x")));
        Assert.NotEqual(OntologyValue.Of("1"), OntologyValue.Number("1"));
        Assert.Equal(OntologyValue.Of("x").GetHashCode(), OntologyValue.Of("x").GetHashCode());
    }

    [Fact]
    public void IsConfirmed_FollowsThingDetailAndLinkStatus()
    {
        Assert.True(Invoices.IsConfirmed("Customer"));
        Assert.True(Invoices.IsConfirmed("Customer", "email"));
        Assert.True(Invoices.IsConfirmed("Invoice", "customer"));
        Assert.False(Invoices.IsConfirmed("Payment"));
        Assert.False(Invoices.IsConfirmed("Payment", "payment_id"));
        Assert.False(Invoices.IsConfirmed("Customer", "amount"));
        Assert.False(Invoices.IsConfirmed("Nobody"));
        var draftLink = Invoices with { Slots = Invoices.Slots.SetItem("customer", Invoices.Slots["customer"].WithAnnotation(OntologyAnnotations.Status, "draft")) };
        Assert.False(draftLink.IsConfirmed("Invoice", "customer"));
    }

    [Fact]
    public void SlotOf_LaysSlotUsageOverTheSlot()
    {
        var document = OntologySerializer.Read("classes:\n  A:\n    slots: [s]\n    slot_usage:\n      s: { required: true, annotations: { x: y } }\n      t: { range: date }\nslots:\n  s: { range: integer, annotations: { x: z, w: v } }\n").Document!;

        var slot = document.SlotOf("A", "s")!;

        Assert.Equal("integer", slot.Range);
        Assert.True(slot.Required);
        Assert.Equal("y", slot.Annotation("x"));
        Assert.Equal("v", slot.Annotation("w"));
        Assert.Equal("date", document.SlotOf("A", "t")!.Range);
        Assert.Null(document.SlotOf("A", "u"));
    }

    [Fact]
    public void SlotNamesOf_FollowsIsAOnceEvenInACycle()
    {
        var document = OntologySerializer.Read("classes:\n  A: { is_a: B, slots: [a] }\n  B: { is_a: A, slots: [b, a] }\n").Document!;

        Assert.Equal(["a", "b"], document.SlotNamesOf("A"));
        Assert.Empty(document.SlotNamesOf("Z"));
    }

    [Fact]
    public void Over_UsageTitleAndAliases_WinWhenSet()
    {
        var slot = new OntologySlot { Title = "has", Aliases = ["a"] };

        Assert.Equal(("owns", "b"), (slot.Over(new() { Title = "owns", Aliases = ["b"] }).Title, slot.Over(new() { Aliases = ["b"] }).Aliases.Single()));
        Assert.Equal(slot, slot.Over(new OntologySlot()));
    }

    [Fact]
    public void HomeOf_SourceTableAndColumn_CompareWithoutCase()
    {
        var hr = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

        Assert.Equal(new OntologyHome("HR-DB", "employees", null), hr.HomeOf("Employee"));
        Assert.Equal(new OntologyHome("hr-db", "Employees", "DESIGNATION"), hr.HomeOf("Designation"));
        Assert.Equal(new OntologyHome("HR-DB", "employees", null).GetHashCode(), hr.HomeOf("Employee")!.Value.GetHashCode());
        Assert.NotEqual(hr.HomeOf("Employee"), hr.HomeOf("Designation"));
        Assert.Null(hr.HomeOf("Nobody"));
        Assert.Null((hr with { Classes = hr.Classes.SetItem("Employee", hr.Classes["Employee"].WithAnnotation(OntologyAnnotations.Table, null)) }).HomeOf("Employee"));
    }

    [Fact]
    public void IdentifierOf_InheritedNoneOrUnknown_SaysWhich()
    {
        var document = OntologySerializer.Read("""
            name: x
            classes:
              Person: { slots: [code, name] }
              Employee: { is_a: Person, slots: [badge] }
              Town: { slots: [name] }
            slots:
              code: { identifier: true }
              name: {}
              badge: {}
            """).Document!;

        Assert.Equal("code", document.IdentifierOf("Person"));
        Assert.Equal("code", document.IdentifierOf("Employee"));
        Assert.Null(document.IdentifierOf("Town"));
        Assert.Null(document.IdentifierOf("Nobody"));
    }

    [Fact]
    public void ValuesOf_PlainThing_IsNull()
    {
        var hr = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

        Assert.Equal("Designation", hr.ValuesOf("Designation"));
        Assert.Null(hr.ValuesOf("Employee"));
        Assert.Null(hr.ValuesOf("Nobody"));
    }

    [Theory]
    [InlineData("line_manager", "Line manager")]
    [InlineData("lineManager", "Line manager")]
    [InlineData("LineManager", "Line manager")]
    [InlineData("_a__b_", "A b")]
    [InlineData("", "")]
    public void Words_SnakeAndCamel_ReadAsWords(string name, string expected) => Assert.Equal(expected, OntologyNames.Words(name));

    [Fact]
    public void Same_IgnoresCaseUnderscoresAndSpaces()
    {
        Assert.True(OntologyNames.Same("line_manager", "Line Manager"));
        Assert.True(OntologyNames.Same("OrderItem", "order_item"));
        Assert.False(OntologyNames.Same("manager", "Employee"));
    }

    [Fact]
    public void WithAnnotation_SetsAndRemoves()
    {
        var thing = new OntologyClass().WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft);

        Assert.False(thing.IsConfirmed);
        Assert.True(thing.WithAnnotation(OntologyAnnotations.Status, null).IsConfirmed);
        Assert.Null(new OntologyClass { Annotations = OntologyMap.Of(("x", OntologyValue.List([]))) }.Annotation("x"));
    }

    [Fact]
    public void Records_CompareByContent()
    {
        Assert.Equal(new OntologyType { TypeOf = "string" }, new OntologyType { TypeOf = "string" });
        Assert.Equal(new OntologyEnum().GetHashCode(), new OntologyEnum().GetHashCode());
        Assert.Equal(new OntologyPermissibleValue().GetHashCode(), new OntologyPermissibleValue().GetHashCode());
        Assert.Equal(new OntologyType().GetHashCode(), new OntologyType().GetHashCode());
        Assert.Equal(new OntologySlot().GetHashCode(), new OntologySlot().GetHashCode());
        Assert.Equal(new OntologyClass { Slots = ["a"] }, new OntologyClass { Slots = ["a"] });
        Assert.Equal(Invoices.GetHashCode(), (Invoices with { }).GetHashCode());
    }

    [Theory]
    [InlineData("$onto:sales", "sales")]
    [InlineData("  $ONTO:Sales ", "Sales")]
    public void Reference_TryParse_OneReference(string text, string name)
    {
        Assert.True(OntologyReference.TryParse(text, out var reference));
        Assert.Equal(name, reference!.Name);
        Assert.Equal("$onto:" + name, reference.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sales")]
    [InlineData("$onto:")]
    [InlineData("$onto:a $onto:b")]
    [InlineData("$store:sales")]
    public void Reference_TryParse_NotOneReference(string? text) => Assert.False(OntologyReference.TryParse(text, out _));

    [Fact]
    public void ReferenceSyntax_OntologyIsReserved()
    {
        Assert.Contains(ReferenceSyntax.Ontology, ReferenceSyntax.All);
        Assert.Same(ReferenceSyntax.Ontology, ReferenceSyntax.FindAny("x $onto:y"));
        Assert.Equal("ontology", ReferenceSyntax.Ontology.Resource);
    }

    [Fact]
    public void DataType_OntologyConvertsToText()
    {
        var converter = DataTypeRegistry.Default.FindConverter(BuiltInDataTypes.Ontology.Id, BuiltInDataTypes.Text.Id);

        var text = (string)converter!.Convert(Invoices);

        Assert.Equal(typeof(OntologyDocument), BuiltInDataTypes.Ontology.ClrType);
        Assert.StartsWith("Ontology · invoices\nInvoices and the customers they bill.\n\nThings:\n- Customer: One customer we bill. Details: id (identifier), name, email. In invoices, customers.", text, StringComparison.Ordinal);
        Assert.Contains("- Payment [draft]", text, StringComparison.Ordinal);
        Assert.EndsWith("Links:\n- Each Invoice customer → one Customer (required)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DataType_OntologyText_DraftLinksLeftOutAndAliasesShown()
    {
        var document = OntologySerializer.Read("classes:\n  A: { aliases: [x], slots: [b] }\n  B: { slots: [id] }\nslots:\n  id: { identifier: true }\n  b: { range: B, multivalued: true, annotations: { neurail.status: draft } }\n").Document!;

        var text = (string)BuiltInDataTypes.OntologyToText.Convert(document);

        Assert.Equal("Ontology\n\nThings:\n- A (also x)\n- B Details: id (identifier).", text);
    }
}
