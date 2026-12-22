using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The edits behind the graph and its panel (M18.3): pure functions from one document to the next.</summary>
public sealed class OntologyMapEditsTests
{
    // Both things list "code"; Order's customer link is Invoice's too, as the draft builder shares equal slots.
    private const string Shop = """
        name: Shop
        imports: [linkml:types]
        classes:
          Customer:
            slots: [customer_id, code]
            annotations: { neurail.source: shop, neurail.table: customers, neurail.status: confirmed }
          Invoice:
            slots: [invoice_id, customer, code]
            annotations: { neurail.source: shop, neurail.table: invoices, neurail.status: confirmed }
          Order:
            slots: [order_id, customer, code]
            annotations: { neurail.source: shop, neurail.table: orders, neurail.status: confirmed }
        slots:
          customer_id: { identifier: true }
          invoice_id: { identifier: true }
          order_id: { identifier: true }
          code: { title: Code, required: true, annotations: { neurail.column: Code } }
          customer: { range: Customer, annotations: { neurail.column: customer_id, neurail.status: draft } }

        """;

    private static OntologyDocument Hr => Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml"));

    private static OntologyDocument Billing => Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml"));

    private static OntologyDocument ShopMap => Read(Shop);

    // The hr map before anyone said that a designation is a thing.
    private static OntologyDocument PlainHr => OntologyMapEdits.RemoveThing(Hr, "Designation");

    [Fact]
    public void AddBlankThing_IsADraftWithNoSourceAndAFreeName()
    {
        var (first, name) = OntologyMapEdits.AddBlankThing(Hr);
        var (second, next) = OntologyMapEdits.AddBlankThing(first);
        var (_, typed) = OntologyMapEdits.AddBlankThing(second, "cost centre");

        Assert.Equal(("Thing", "Thing2", "cost_centre"), (name, next, typed));
        Assert.False(first.Classes["Thing"].IsConfirmed);
        Assert.Null(first.HomeOf("Thing"));
        Assert.Contains("can't be a thing's name", Refused(() => OntologyMapEdits.AddBlankThing(Hr, "employee")), StringComparison.Ordinal);
    }

    [Fact]
    public void AddSuggested_BringsDeclaredLinksWhoseOtherEndIsOnTheMap()
    {
        var document = OntologyMapEdits.AddSuggested(new OntologyDocument(), ShopMap, ["Customer", "Invoice"]);

        var link = Assert.Single(OntologyMapEdits.Links(document));
        Assert.Equal(("Invoice", "customer", "Customer", false), (link.Thing, link.Name, link.Target, link.Confirmed));
        Assert.Equal(document, OntologyMapEdits.AddSuggested(document, ShopMap, ["Customer"]));
    }

    [Fact]
    public void AddSuggested_OtherEndMissing_LeavesAPlainDetail()
    {
        var document = OntologyMapEdits.AddSuggested(new OntologyDocument(), ShopMap, ["Invoice"]);

        Assert.Empty(OntologyMapEdits.Links(document));
        Assert.Equal("customer_id", document.SlotOf("Invoice", "customer")!.Annotation(OntologyAnnotations.Column));
        Assert.Null(document.SlotOf("Invoice", "customer")!.Range);
    }

    [Fact]
    public void AddSuggested_LaterOtherEnd_RestoresTheDraftLinkBothWays()
    {
        var invoiceFirst = OntologyMapEdits.AddSuggested(OntologyMapEdits.AddSuggested(new OntologyDocument(), ShopMap, ["Invoice"]), ShopMap, ["Customer"]);
        var renamed = OntologyMapEdits.Rename(OntologyMapEdits.AddSuggested(new OntologyDocument(), ShopMap, ["Customer"]), "Customer", "Client");
        var customerFirst = OntologyMapEdits.AddSuggested(renamed, ShopMap, ["Order"]);

        Assert.Equal(("Invoice", "Customer", false), Assert.Single(OntologyMapEdits.Links(invoiceFirst)) is var a ? (a.Thing, a.Target, a.Confirmed) : default);
        Assert.Equal(("Order", "Client", false), Assert.Single(OntologyMapEdits.Links(customerFirst)) is var b ? (b.Thing, b.Target, b.Confirmed) : default);
    }

    [Fact]
    public void AddColumnThing_MakesTheThingItsIdAndTheLink()
    {
        var (document, made, link) = OntologyMapEdits.AddColumnThing(PlainHr, "Employee", "designation");

        Assert.Equal(("Designation", "designation"), (made, link));
        Assert.Equal(Hr.Classes["Designation"] with { Description = null }, document.Classes["Designation"]);
        Assert.Equal(Hr.Slots["designation_name"], document.Slots["designation_name"]);
        Assert.Equal((Hr.Slots["designation"].Range, "Designation", true), (document.Slots["designation"].Range, document.Slots["designation"].Annotation(OntologyAnnotations.Column), document.IsConfirmed("Employee", "designation")));
        Assert.Equal(Hr.Classes["Employee"].Slots, document.Classes["Employee"].Slots);
        Assert.Equal("JobTitle", OntologyMapEdits.AddColumnThing(OntologyMapEdits.RenameSlot(PlainHr, "Employee", "designation", "job_title").Document, "Employee", "job_title").Thing);
    }

    [Fact]
    public void AddColumnThing_ADraftParent_MakesDrafts()
    {
        var parent = PlainHr with { Classes = PlainHr.Classes.SetItem("Employee", PlainHr.Classes["Employee"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) };

        var (document, made, link) = OntologyMapEdits.AddColumnThing(parent, "Employee", "designation");

        Assert.False(document.Classes[made].IsConfirmed);
        Assert.Equal(OntologyAnnotations.Draft, document.Slots[link].Annotation(OntologyAnnotations.Status));
    }

    [Fact]
    public void AddColumnThing_ConfidentialOrIdDetail_IsRefusedOrWarned()
    {
        var secret = OntologyMapEdits.MarkConfidential(PlainHr, "Employee", "designation");

        var (document, made, link) = OntologyMapEdits.AddColumnThing(secret, "Employee", "designation");

        // The values are as confidential on both ends of the link.
        Assert.True(ThingLook.IsConfidential("designation_name", document.SlotOf(made, "designation_name")!));
        Assert.True(ThingLook.IsConfidential(link, document.SlotOf("Employee", link)!));
        Assert.Contains("is the ID", Refused(() => OntologyMapEdits.AddColumnThing(Hr, "Employee", "emp_id")), StringComparison.Ordinal);
        Assert.Contains("is a link already", Refused(() => OntologyMapEdits.AddColumnThing(Hr, "Employee", "manager")), StringComparison.Ordinal);
        var (blank, thing) = OntologyMapEdits.AddBlankThing(Hr);
        Assert.Contains("no data yet", Refused(() => OntologyMapEdits.AddColumnThing(OntologyMapEdits.AddDetail(blank, thing, "colour").Document, thing, "colour")), StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveThing_TurnsLinksToItIntoPlainDetails()
    {
        var document = OntologyMapEdits.RemoveThing(Billing, "Customer");

        Assert.Equal(["Invoice", "Payment"], document.Classes.Keys);
        Assert.Contains("customer", document.Classes["Invoice"].Slots);
        Assert.Equal((null, "customer_id"), (document.Slots["customer"].Range, document.Slots["customer"].Annotation(OntologyAnnotations.Column)));
        Assert.DoesNotContain("email", document.Slots.Keys);
        Assert.Contains("id", Billing.Slots.Keys);
    }

    [Fact]
    public void RemoveThing_TakesThingsMadeFromItsColumns()
    {
        Assert.Equal(["Designation"], OntologyMapEdits.MadeFrom(Hr, "Employee"));
        Assert.Empty(OntologyMapEdits.MadeFrom(Hr, "Designation"));

        var document = OntologyMapEdits.RemoveThing(Hr, "Employee");

        Assert.Empty(document.Classes);
        Assert.Empty(document.Slots);
    }

    [Fact]
    public void AddDetail_SharesAnEqualSlotElseNamesItAfterTheThing()
    {
        var (blank, thing) = OntologyMapEdits.AddBlankThing(ShopMap, "Return");

        var (shared, same) = OntologyMapEdits.AddDetail(blank, thing, "note");
        var (again, first) = OntologyMapEdits.AddDetail(shared, "Order", "note");
        var (other, own) = OntologyMapEdits.AddDetail(again, "Invoice", "note", "Remarks");

        Assert.Equal(("note", "note", "invoice_note"), (same, first, own));
        Assert.Equal("Remarks", other.Slots["invoice_note"].Annotation(OntologyAnnotations.Column));
        Assert.Contains("already", Refused(() => OntologyMapEdits.AddDetail(shared, thing, "Note")), StringComparison.Ordinal);
        Assert.Contains("nothing else", Refused(() => OntologyMapEdits.AddDetail(Hr, "Designation", "grade")), StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveDetail_DropsTheSlotOnlyWhenNothingElseListsIt()
    {
        var once = OntologyMapEdits.RemoveDetail(ShopMap, "Invoice", "code");
        var all = OntologyMapEdits.RemoveDetail(OntologyMapEdits.RemoveDetail(once, "Order", "code"), "Customer", "code");

        Assert.Contains("code", once.Slots.Keys);
        Assert.Contains("code", once.Classes["Order"].Slots);
        Assert.DoesNotContain("code", all.Slots.Keys);
        Assert.Contains("made from", Refused(() => OntologyMapEdits.RemoveDetail(Hr, "Designation", "designation_name")), StringComparison.Ordinal);
    }

    [Fact]
    public void RenameSlot_InPlace_KeepsItsPlaceAndItsColumn()
    {
        var (document, name) = OntologyMapEdits.RenameSlot(Billing, "Invoice", "amount", "total due");

        Assert.Equal("total_due", name);
        Assert.Equal(["invoice_id", "customer", "total_due", "issued"], document.Classes["Invoice"].Slots);
        Assert.Equal("amount", document.Slots["total_due"].Annotation(OntologyAnnotations.Column));
        Assert.Equal(Billing.Slots.Keys.ToList().IndexOf("amount"), document.Slots.Keys.ToList().IndexOf("total_due"));
    }

    [Fact]
    public void RenameSlot_SharedSlot_CopiesForThisThingOnly()
    {
        var (document, name) = OntologyMapEdits.RenameSlot(ShopMap, "Invoice", "code", "number");

        Assert.Equal("number", name);
        Assert.Equal(["invoice_id", "customer", "number"], document.Classes["Invoice"].Slots);
        Assert.Equal(ShopMap.Slots["code"], document.Slots["code"]);
        Assert.Equal(ShopMap.Slots["code"], document.Slots["number"]);
        Assert.Equal(ShopMap.Classes["Order"], document.Classes["Order"]);
    }

    [Fact]
    public void RenameSlot_TakenEmptyOrNotAName_SaysWhy()
    {
        Assert.Contains("already", Refused(() => OntologyMapEdits.RenameSlot(Hr, "Employee", "salary", "First_Name")), StringComparison.Ordinal);
        Assert.Contains("Give it a name", Refused(() => OntologyMapEdits.RenameSlot(Hr, "Employee", "salary", "  ")), StringComparison.Ordinal);
        Assert.Contains("can't be a name", Refused(() => OntologyMapEdits.RenameSlot(Hr, "Employee", "salary", "£")), StringComparison.Ordinal);

        // Another thing's name for something else: this one is told apart by the thing.
        Assert.Equal("employee_designation_name", OntologyMapEdits.RenameSlot(Hr, "Employee", "salary", "designation_name").Slot);
    }

    [Fact]
    public void SetSlot_SharedSlot_WritesSlotUsage()
    {
        var document = OntologyMapEdits.ConfirmLink(ShopMap, "Invoice", "customer", 0.876);

        Assert.Equal(ShopMap.Slots, document.Slots);
        Assert.True(document.IsConfirmed("Invoice", "customer"));
        Assert.Equal("0.88", document.SlotOf("Invoice", "customer")!.Annotation(OntologyAnnotations.Match));
        Assert.False(document.IsConfirmed("Order", "customer"));
        Assert.DoesNotContain(OntologyValidator.Default.Validate(document), issue => issue.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void SetSlot_WhatSlotUsageCantSay_GivesTheThingItsOwnCopy()
    {
        var optional = OntologyMapEdits.SetSlot(ShopMap, "Invoice", "code", slot => slot with { Required = null });

        Assert.Equal("invoice_code", OntologyMapEdits.Follow(ShopMap, optional, "Invoice", "code"));
        Assert.Equal(["invoice_id", "customer", "invoice_code"], optional.Classes["Invoice"].Slots);
        Assert.Null(optional.Slots["invoice_code"].Required);
        Assert.True(optional.SlotOf("Order", "code")!.Required);
    }

    [Fact]
    public void SetSlot_ADetailFromAParent_NarrowsItOrSaysWhereItComesFrom()
    {
        var document = ShopMap with { Classes = ShopMap.Classes.SetItem("Refund", new OntologyClass { IsA = "Invoice" }) };

        var narrowed = OntologyMapEdits.SetSlot(document, "Refund", "invoice_id", slot => slot with { Description = "Of the refund." });

        Assert.Equal("Of the refund.", narrowed.SlotOf("Refund", "invoice_id")!.Description);
        Assert.Null(narrowed.SlotOf("Invoice", "invoice_id")!.Description);
        Assert.Contains("comes from", Refused(() => OntologyMapEdits.SetSlot(document, "Refund", "code", slot => slot with { Title = null })), StringComparison.Ordinal);
        Assert.Contains("comes from", Refused(() => OntologyMapEdits.RenameSlot(document, "Refund", "code", "number")), StringComparison.Ordinal);
        Assert.Contains("comes from", Refused(() => OntologyMapEdits.RemoveDetail(document, "Refund", "code")), StringComparison.Ordinal);
        Assert.Null(OntologyMapEdits.RemoveThing(document, "Invoice").Classes["Refund"].IsA);
    }

    [Fact]
    public void SetIdentifier_MovesItAndClearsMatchesOfLinksToTheThing()
    {
        var measured = OntologyMapEdits.ConfirmLink(ShopMap, "Invoice", "customer", 1);

        var document = OntologyMapEdits.SetIdentifier(measured, "Customer", "code");
        var hr = OntologyMapEdits.SetIdentifier(Hr, "Employee", "last_name");

        Assert.Equal(["code"], Ids(document, "Customer"));
        Assert.Equal(["invoice_id"], Ids(document, "Invoice"));
        Assert.Null(document.SlotOf("Invoice", "customer")!.Annotation(OntologyAnnotations.Match));
        Assert.True(document.IsConfirmed("Invoice", "customer"));
        Assert.Equal(["last_name"], Ids(hr, "Employee"));
        Assert.Null(hr.Slots["manager"].Annotation(OntologyAnnotations.Match));
        Assert.Empty(Ids(OntologyMapEdits.SetIdentifier(Hr, "Employee", null), "Employee"));
        Assert.Contains("is a link", Refused(() => OntologyMapEdits.SetIdentifier(Hr, "Employee", "manager")), StringComparison.Ordinal);
        Assert.Contains("made from a column", Refused(() => OntologyMapEdits.SetIdentifier(Hr, "Designation", "designation_name")), StringComparison.Ordinal);
    }

    [Fact]
    public void SetUsable_Off_MakesTheDetailADraft()
    {
        var off = OntologyMapEdits.SetUsable(Hr, "Employee", "salary", false);

        Assert.False(off.IsConfirmed("Employee", "salary"));
        Assert.Equal(Hr, OntologyMapEdits.SetUsable(off, "Employee", "salary", true));
        var shared = OntologyMapEdits.SetUsable(ShopMap, "Invoice", "code", false);
        Assert.Equal((false, true), (shared.IsConfirmed("Invoice", "code"), shared.IsConfirmed("Order", "code")));
    }

    [Fact]
    public void SetAllowedValues_WritesAnEnumAndRemovesItWhenEmpty()
    {
        var listed = OntologyMapEdits.SetAllowedValues(Billing, "Customer", "name", ["Acme", " Globex ", "acme", ""]);
        var changed = OntologyMapEdits.SetAllowedValues(listed, "Customer", "name", ["Initech"]);

        Assert.Equal(["Acme", "Globex"], listed.Enums["name_values"].PermissibleValues.Keys);
        Assert.Equal("name_values", listed.Slots["name"].Range);
        Assert.Equal(["Initech"], changed.Enums["name_values"].PermissibleValues.Keys);
        Assert.Equal(Billing, OntologyMapEdits.SetAllowedValues(changed, "Customer", "name", []));
        Assert.Empty(OntologyMapEdits.RemoveDetail(listed, "Customer", "name").Enums);
    }

    [Fact]
    public void SwapLink_PutsTheValueOnTheOtherThing()
    {
        var (document, thing, link) = OntologyMapEdits.SwapLink(OntologyMapEdits.SetSlot(Billing, "Invoice", "customer", slot => slot with { Title = "bills" }), "Invoice", "customer");

        var turned = Assert.Single(OntologyMapEdits.Links(document));
        Assert.Equal(("Customer", "Invoice", false, "bills"), (turned.Thing, turned.Target, turned.Confirmed, turned.Title));
        Assert.Equal(("Customer", turned.Name), (thing, link));
        Assert.Equal("customer_id", document.SlotOf("Invoice", "customer")!.Annotation(OntologyAnnotations.Column));
        Assert.Contains("no other way round", Refused(() => OntologyMapEdits.SwapLink(Hr, "Employee", "manager")), StringComparison.Ordinal);
        Assert.Contains("holds the value", Refused(() => OntologyMapEdits.SwapLink(Hr, "Employee", "designation")), StringComparison.Ordinal);
    }

    [Fact]
    public void MatchOn_TakesTheDetailsPlaceAndClearsTheMatch()
    {
        var document = OntologyMapEdits.MatchOn(Hr, "Employee", "manager", "salary");

        Assert.Equal(["emp_id", "first_name", "last_name", "manager", "designation"], document.Classes["Employee"].Slots);
        Assert.Equal(("Salary", null), (document.Slots["manager"].Annotation(OntologyAnnotations.Column), document.Slots["manager"].Annotation(OntologyAnnotations.Match)));
        Assert.DoesNotContain("salary", document.Slots.Keys);
        Assert.Contains("the ID", Refused(() => OntologyMapEdits.MatchOn(Hr, "Employee", "manager", "emp_id")), StringComparison.Ordinal);

        var nothing = OntologyMapEdits.MatchOn(Hr, "Employee", "manager", null);
        Assert.Null(OntologyMapEdits.MatchColumn(nothing, "Employee", "manager"));
        Assert.Contains("matched on", OntologyMapEdits.WhyNotConfirm(nothing, "Employee", "manager"), StringComparison.Ordinal);
    }

    [Fact]
    public void MatchOn_AConfidentialDetail_KeepsItConfidential()
    {
        var marked = OntologyMapEdits.MarkConfidential(Hr, "Employee", "last_name");

        var document = OntologyMapEdits.MatchOn(marked, "Employee", "manager", "last_name");
        var (drawn, link) = OntologyMapEdits.AddLink(marked, "Employee", "Employee", LinkCardinality.One, "last_name");

        Assert.True(ThingLook.IsConfidential("manager", document.SlotOf("Employee", "manager")!));
        Assert.True(ThingLook.IsConfidential(link, drawn.SlotOf("Employee", link)!));
    }

    [Fact]
    public void AddLink_ToItself_UsesADetailThatIsNotTheIdAndNamesItAfterTheDetail()
    {
        var plain = OntologyMapEdits.RenameSlot(OntologyMapEdits.RejectLink(Hr, "Employee", "manager"), "Employee", "manager", "MgrID").Document;

        var (document, name) = OntologyMapEdits.AddLink(plain, "Employee", "Employee", LinkCardinality.One, "MgrID");
        var (guessed, unnamed) = OntologyMapEdits.AddLink(plain, "Employee", "Employee", LinkCardinality.One, null);

        Assert.Equal("mgr", name);
        Assert.Equal(("MgrID", false, null), (document.Slots["mgr"].Annotation(OntologyAnnotations.Column), document.IsConfirmed("Employee", "mgr"), document.Slots["mgr"].Title));
        Assert.DoesNotContain("MgrID", document.Slots.Keys);
        Assert.Equal("employee", unnamed);
        Assert.Null(guessed.Slots["employee"].Annotation(OntologyAnnotations.Column));
        Assert.Contains("the ID", Refused(() => OntologyMapEdits.AddLink(plain, "Employee", "Employee", LinkCardinality.One, "emp_id")), StringComparison.Ordinal);
        Assert.DoesNotContain("emp_id", OntologyMapEdits.MatchChoices(plain, "Employee", "Employee"));
        Assert.Contains("emp_id", OntologyMapEdits.MatchChoices(plain, "Employee", "Designation"));
    }

    [Fact]
    public void RejectLink_MatchedOnNothing_RemovesIt_SoNoDetailReadsAColumnThatIsNotThere()
    {
        var (drawn, name) = OntologyMapEdits.AddLink(Hr, "Employee", "Employee", LinkCardinality.One, null);

        var document = OntologyMapEdits.RejectLink(drawn, "Employee", name);

        Assert.Equal(Hr, document);
    }

    [Fact]
    public void AddLink_ToAThingMadeFromItsColumn_MatchesOnThatColumn()
    {
        var plain = OntologyMapEdits.RejectLink(Hr, "Employee", "designation");

        var (document, name) = OntologyMapEdits.AddLink(plain, "Employee", "Designation", LinkCardinality.One, null);

        Assert.Equal("Designation", document.Slots[name].Annotation(OntologyAnnotations.Column));
        Assert.Equal(Hr.Classes["Employee"].Slots, document.Classes["Employee"].Slots);
        Assert.Contains("can't hold a link", Refused(() => OntologyMapEdits.AddLink(Hr, "Designation", "Employee", LinkCardinality.One, null)), StringComparison.Ordinal);
    }

    [Fact]
    public void AddLink_ADetailAnotherThingListsToo_LeavesThatThingAsItWas()
    {
        var plain = OntologyMapEdits.RejectLink(ShopMap, "Invoice", "customer");
        plain = OntologyMapEdits.RejectLink(plain, "Order", "customer");

        var (document, name) = OntologyMapEdits.AddLink(plain, "Invoice", "Customer", LinkCardinality.One, "code");

        Assert.Equal("Code", document.SlotOf("Invoice", name)!.Annotation(OntologyAnnotations.Column));
        Assert.Contains("code", document.Classes["Order"].Slots);
        Assert.False(document.IsLink(document.SlotOf("Order", "code")!));
    }

    [Fact]
    public void ConfirmAll_ConfirmsWhatCouldBeConfirmedAlone()
    {
        var (drawn, bare) = OntologyMapEdits.AddLink(ShopMap, "Order", "Invoice", LinkCardinality.One, null);
        var (document, _) = OntologyMapEdits.AddBlankThing(drawn);

        var confirmed = OntologyMapEdits.ConfirmAll(document);

        Assert.All(confirmed.Classes.Values, thing => Assert.True(thing.IsConfirmed));
        Assert.Equal([bare], OntologyMapEdits.Links(confirmed).Where(link => !link.Confirmed).Select(link => link.Name));
        Assert.Equal(Hr, OntologyMapEdits.ConfirmAll(Hr));
    }

    [Fact]
    public void WhyNotConfirm_NamesWhatIsMissing()
    {
        var noId = OntologyMapEdits.SetIdentifier(ShopMap, "Customer", null);
        var (blank, thing) = OntologyMapEdits.AddBlankThing(ShopMap);
        var (drawn, link) = OntologyMapEdits.AddLink(blank, "Order", thing, LinkCardinality.One, "code");

        Assert.Null(OntologyMapEdits.WhyNotConfirm(ShopMap, "Invoice", "customer"));
        Assert.Contains("Customer has no ID", OntologyMapEdits.WhyNotConfirm(noId, "Invoice", "customer"), StringComparison.Ordinal);
        Assert.Contains("Thing has no data yet", OntologyMapEdits.WhyNotConfirm(drawn, "Order", link), StringComparison.Ordinal);
    }

    [Fact]
    public void TieToData_GivesABlankThingItsHomeOnce()
    {
        var (blank, thing) = OntologyMapEdits.AddBlankThing(Hr, "Department");

        var tied = OntologyMapEdits.TieToData(blank, thing, "hr-db", "Departments");

        Assert.Equal(new OntologyHome("hr-db", "Departments", null), tied.HomeOf("Department"));
        Assert.Contains("data already", Refused(() => OntologyMapEdits.TieToData(tied, thing, "x", "y")), StringComparison.Ordinal);
    }

    public static TheoryData<string> Edits => [.. AllEdits.Keys];

    private static Dictionary<string, Func<OntologyDocument, OntologyDocument>> AllEdits { get; } = new()
    {
        ["rename"] = map => OntologyMapEdits.Rename(map, "Employee", "Person"),
        ["describe"] = map => OntologyMapEdits.Describe(map, "Designation", "A job."),
        ["aliases"] = map => OntologyMapEdits.SetAliases(map, "Employee", ["colleague"]),
        ["blank"] = map => OntologyMapEdits.AddBlankThing(map).Document,
        ["tie"] = map => OntologyMapEdits.TieToData(OntologyMapEdits.AddBlankThing(map).Document, "Thing", "hr-db", "Departments"),
        ["column thing"] = map => OntologyMapEdits.AddColumnThing(map, "Employee", "last_name").Document,
        ["remove thing"] = map => OntologyMapEdits.RemoveThing(map, "Designation"),
        ["add detail"] = map => OntologyMapEdits.AddDetail(map, "Employee", "hired", "HiredOn", "date").Document,
        ["remove detail"] = map => OntologyMapEdits.RemoveDetail(map, "Employee", "salary"),
        ["remove link"] = map => OntologyMapEdits.RemoveDetail(map, "Employee", "manager"),
        ["rename detail"] = map => OntologyMapEdits.RenameSlot(map, "Employee", "salary", "pay").Document,
        ["far end"] = map => OntologyMapEdits.RenameSlot(map, "Employee", "manager", "line manager").Document,
        ["id"] = map => OntologyMapEdits.SetIdentifier(map, "Employee", "last_name"),
        ["not used"] = map => OntologyMapEdits.SetUsable(map, "Employee", "salary", false),
        ["allowed values"] = map => OntologyMapEdits.SetAllowedValues(map, "Employee", "last_name", ["Shah", "Patel"]),
        ["confidential"] = map => OntologyMapEdits.MarkConfidential(map, "Employee", "last_name"),
        ["match on"] = map => OntologyMapEdits.MatchOn(map, "Employee", "manager", "salary"),
        ["match on nothing"] = map => OntologyMapEdits.MatchOn(map, "Employee", "manager", null),
        ["turn back"] = map => OntologyMapEdits.RejectLink(map, "Employee", "manager"),
        ["draw"] = map => OntologyMapEdits.AddLink(map, "Employee", "Employee", LinkCardinality.Many, "last_name").Document,
        ["confirm all"] = OntologyMapEdits.ConfirmAll,
    };

    [Fact]
    public void ConfidentialByItsName_StaysSoUnderAnyOtherName()
    {
        var document = Read("""
            classes:
              Person:
                slots: [id, salary]
                annotations: { neurail.source: hr, neurail.table: people, neurail.status: confirmed }
              Band:
                slots: [band_id]
                annotations: { neurail.source: hr, neurail.table: bands, neurail.status: confirmed }
            slots:
              id: { identifier: true }
              salary: { annotations: { neurail.column: X1 } }
              band_id: { identifier: true }
            """);

        var (renamed, name) = OntologyMapEdits.RenameSlot(document, "Person", "salary", "amount");
        Assert.Equal("confidential", renamed.SlotOf("Person", name)!.Annotation(OntologyAnnotations.Sensitivity));

        var (linked, link) = OntologyMapEdits.AddLink(document, "Person", "Band", LinkCardinality.One, "salary");
        Assert.Equal(("X1", "confidential"), (OntologyMapEdits.MatchColumn(linked, "Person", link), linked.SlotOf("Person", link)!.Annotation(OntologyAnnotations.Sensitivity)));

        var (split, thing, _) = OntologyMapEdits.AddColumnThing(document, "Person", "salary", "Level");
        Assert.All(split.SlotNamesOf(thing), detail => Assert.Equal(NeuRail.Core.Data.Sensitivity.Confidential, OntologySensitivity.Of(detail, split.SlotOf(thing, detail)!)));
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void EveryEdit_OnHr_StillValidatesAndRoundTrips(string edit)
    {
        var before = Hr;
        var document = AllEdits[edit](before);

        Assert.DoesNotContain(OntologyValidator.Default.Validate(document), issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(document, OntologySerializer.Read(OntologySerializer.Write(document, OntologyFormat.Yaml)).Document);
        Assert.Equal(document, OntologySerializer.Read(OntologySerializer.Write(document, OntologyFormat.Json), OntologyFormat.Json).Document);
        Assert.Equal(Hr, before);
    }

    private static string[] Ids(OntologyDocument document, string thing) => [.. document.SlotNamesOf(thing).Where(name => document.SlotOf(thing, name)!.Identifier == true)];

    private static string Refused(Func<object> edit) => Assert.Throws<ArgumentException>(edit).Message;

    private static OntologyDocument Read(string text) => OntologySerializer.Read(text).Document!;
}
