using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>Compare with suggested and reset to suggested at every scope (spec §5.3, Q-O4).</summary>
public sealed class OntologyDiffTests
{
    private static readonly OntologyDocument Suggested = Read("""
        name: suggested
        classes:
          Customers:
            description: One row per customer.
            slots: [id, name]
            annotations: { neurail.source: db, neurail.table: customers, neurail.status: draft }
          Invoices:
            slots: [invoice_id, customer]
            annotations: { neurail.source: db, neurail.table: invoices, neurail.status: draft }
          Sheet:
            slots: [cell]
            annotations: { neurail.source: $store:files, neurail.table: a.csv, neurail.status: draft }
        slots:
          id: { identifier: true, range: integer }
          name: {}
          invoice_id: { identifier: true, range: integer }
          customer: { range: Customers, annotations: { neurail.column: customer_id, neurail.status: draft } }
          cell: {}
        """);

    // The user renamed Customers to Customer, described a detail, confirmed things, added a link and a thing, dropped Sheet.
    private static readonly OntologyDocument Edited = Read("""
        name: mine
        classes:
          Customer:
            description: A person who buys.
            aliases: [client]
            slots: [id, name, best_invoice]
            annotations: { neurail.source: db, neurail.table: customers, neurail.status: confirmed }
          Invoices:
            slots: [invoice_id, customer]
            annotations: { neurail.source: db, neurail.table: invoices, neurail.status: confirmed }
          Note: {}
        slots:
          id: { identifier: true, range: integer }
          name: { description: Full name. }
          invoice_id: { identifier: true, range: integer }
          customer: { range: Customer, annotations: { neurail.column: customer_id, neurail.status: confirmed } }
          best_invoice: { range: Invoices }
        """);

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml).Document!;

    [Fact]
    public void Compare_Same_NoChanges() => Assert.Empty(OntologyDiff.Compare(Suggested, Suggested));

    [Fact]
    public void Compare_Edited_ListsThingsThenSlots()
    {
        var changes = OntologyDiff.Compare(Edited, Suggested);

        Assert.Equal(
            [
                (OntologyChangeKind.Changed, OntologyScopeKind.Thing, "Customer"),
                (OntologyChangeKind.Changed, OntologyScopeKind.Thing, "Invoices"),
                (OntologyChangeKind.Added, OntologyScopeKind.Thing, "Note"),
                (OntologyChangeKind.Removed, OntologyScopeKind.Thing, "Sheet"),
                (OntologyChangeKind.Changed, OntologyScopeKind.Detail, "name"),
                (OntologyChangeKind.Changed, OntologyScopeKind.Link, "customer"),
                (OntologyChangeKind.Added, OntologyScopeKind.Link, "best_invoice"),
                (OntologyChangeKind.Removed, OntologyScopeKind.Detail, "cell"),
            ],
            changes.Select(change => (change.Kind, change.Scope.Kind, change.Scope.Name!)));
        Assert.Contains("Customers", changes[0].Message, StringComparison.Ordinal);
        Assert.Equal("Customer", changes[4].Scope.Thing);
    }

    [Fact]
    public void Reset_Detail_BringsBackTheSlotOnly()
    {
        var reset = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Detail("Customer", "name"));

        Assert.Equal(new OntologySlot(), reset.Slots["name"]);
        Assert.Equal(Edited.Classes, reset.Classes);
    }

    [Fact]
    public void Reset_Thing_KeepsItsNameAndTheLinksTheUserAdded()
    {
        var reset = OntologyDiff.Reset(Edited, Suggested, OntologyScope.ForThing("Customer"));

        var customer = reset.Classes["Customer"];
        Assert.Equal("One row per customer.", customer.Description);
        Assert.Empty(customer.Aliases);
        Assert.Equal(["id", "name", "best_invoice"], customer.Slots);
        Assert.Equal(OntologyAnnotations.Draft, customer.Annotation(OntologyAnnotations.Status));
        Assert.Equal(new OntologySlot(), reset.Slots["name"]);
        Assert.Equal(Edited.Classes["Invoices"], reset.Classes["Invoices"]);
    }

    [Fact]
    public void Reset_Link_RenamesItsRangeToTheUsersName()
    {
        var reset = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Link("customer"));

        Assert.Equal("Customer", reset.Slots["customer"].Range);
        Assert.Equal(OntologyAnnotations.Draft, reset.Slots["customer"].Annotation(OntologyAnnotations.Status));
    }

    [Fact]
    public void Reset_DetailMissingFromItsThing_AddsItBack()
    {
        var edited = Edited with { Classes = Edited.Classes.SetItem("Customer", Edited.Classes["Customer"] with { Slots = ["id"] }) };

        var reset = OntologyDiff.Reset(edited, Suggested, OntologyScope.Detail("Customer", "name"));

        Assert.Equal(["id", "name"], reset.Classes["Customer"].Slots);
    }

    [Fact]
    public void Reset_SlotUsage_FollowsTheSuggestion()
    {
        var suggested = Read("classes:\n  A:\n    slots: [s]\n    slot_usage:\n      s: { required: true }\nslots:\n  s: {}\n");
        var edited = Read("classes:\n  A:\n    slots: [s]\n    slot_usage:\n      s: { required: false }\nslots:\n  s: {}\n");
        var plain = Read("classes:\n  A:\n    slots: [s]\nslots:\n  s: {}\n");

        Assert.Equal(suggested, OntologyDiff.Reset(edited, suggested, OntologyScope.Detail("A", "s")));
        Assert.Equal(plain, OntologyDiff.Reset(edited, plain, OntologyScope.Detail(null, "s")));
    }

    [Fact]
    public void Reset_Source_ResetsItsThingsAndBringsBackMissingOnes()
    {
        var reset = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Source("$store:files"));

        Assert.Equal(Suggested.Classes["Sheet"], reset.Classes["Sheet"]);
        Assert.Equal(Edited.Classes["Customer"], reset.Classes["Customer"]);
    }

    [Fact]
    public void Reset_SourceOfDatabase_ResetsRenamedThings()
    {
        var reset = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Source("DB"));

        Assert.Equal("One row per customer.", reset.Classes["Customer"].Description);
        Assert.False(reset.Classes["Invoices"].IsConfirmed);
    }

    [Fact]
    public void Reset_Whole_KeepsAddedLinksUnlessAsked()
    {
        var kept = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Whole);
        var dropped = OntologyDiff.Reset(Edited, Suggested, OntologyScope.Whole, keepAddedLinks: false);

        Assert.Equal("mine", kept.Name);
        Assert.Equal(["id", "name", "best_invoice"], kept.Classes["Customers"].Slots);
        Assert.Equal("Invoices", kept.Slots["best_invoice"].Range);
        Assert.Equal(Suggested with { Name = "mine" }, dropped);
    }

    [Theory]
    [InlineData(OntologyScopeKind.Thing, "Note", false)]
    [InlineData(OntologyScopeKind.Thing, "Sheet", true)]
    [InlineData(OntologyScopeKind.Thing, null, false)]
    [InlineData(OntologyScopeKind.Link, "best_invoice", false)]
    [InlineData(OntologyScopeKind.Detail, "name", true)]
    [InlineData(OntologyScopeKind.Source, "elsewhere", false)]
    [InlineData(OntologyScopeKind.Whole, null, true)]
    public void CanReset_OnlyWhatNeuRailSuggested(OntologyScopeKind kind, string? name, bool expected) =>
        Assert.Equal(expected, OntologyDiff.CanReset(Edited, Suggested, new OntologyScope(kind, name)));

    [Fact]
    public void Reset_SomethingNeverSuggested_ChangesNothing() =>
        Assert.Same(Edited, OntologyDiff.Reset(Edited, Suggested, OntologyScope.ForThing("Note")));

    private static readonly OntologyDocument Hr = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

    // NeuRail's guess for one Employees table: one thing, under another name than the user's.
    private static readonly OntologyDocument HrSuggested = Read("""
        classes:
          Person:
            slots: [emp_id]
            annotations: { neurail.source: HR-DB, neurail.table: employees, neurail.status: draft }
        slots:
          emp_id: { range: integer }
        """);

    [Fact]
    public void Compare_ThingMadeFromAColumn_IsAddedNotPairedWithItsTable()
    {
        // Designation comes first, so by source and table alone it would take Person.
        var document = Hr with { Classes = OntologyMap.Of(("Designation", Hr.Classes["Designation"]), ("Employee", Hr.Classes["Employee"])) };

        var changes = OntologyDiff.Compare(document, HrSuggested);

        Assert.Contains(changes, change => change is { Kind: OntologyChangeKind.Added, Scope.Name: "Designation" });
        Assert.Contains(changes, change => change is { Kind: OntologyChangeKind.Changed, Scope.Name: "Employee" });
        Assert.DoesNotContain(changes, change => change is { Kind: OntologyChangeKind.Removed, Scope.Kind: OntologyScopeKind.Thing });
        Assert.False(OntologyDiff.CanReset(document, HrSuggested, OntologyScope.ForThing("Designation")));
    }

    [Fact]
    public void Compare_ColumnThingNamedLikeTheSuggestion_IsNotPairedWithIt()
    {
        var document = Hr with { Classes = OntologyMap.Of(("Person", Hr.Classes["Designation"])) };

        Assert.Contains(OntologyDiff.Compare(document, HrSuggested), change => change is { Kind: OntologyChangeKind.Added, Scope.Name: "Person" });
        Assert.Same(document, OntologyDiff.Reset(document, HrSuggested, OntologyScope.ForThing("Person")));
    }

    [Fact]
    public void Reset_RowThingRenamed_StillPairsByItsHome()
    {
        var reset = OntologyDiff.Reset(Hr, HrSuggested, OntologyScope.ForThing("Employee"));

        Assert.False(reset.Classes["Employee"].IsConfirmed);
        Assert.Equal(Hr.Classes["Designation"], reset.Classes["Designation"]);
    }
}
