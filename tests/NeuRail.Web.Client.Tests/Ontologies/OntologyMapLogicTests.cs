using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The Data Map's logic without the page (M11.2c): the typed grammar, map edits, layout, question preview, health and Why?.</summary>
public sealed class OntologyMapLogicTests
{
    private static OntologyDocument Map => OntologySerializer.Read(OntologySamples.Map).Document!;

    [Fact]
    public void Parse_CallCustMstrCustomer_RenamesTheThingFoundByItsTable()
    {
        var (proposal, problem) = OntologyCommands.Parse("call cust_mstr Customer", Map);

        Assert.Null(problem);
        Assert.Equal("Rename CustMstr to Customer", proposal!.Text);
        var renamed = proposal.Apply(Map);
        Assert.Equal(["Customer", "Invoice"], renamed.Classes.Keys);
        Assert.Equal("cust_mstr", renamed.Classes["Customer"].Annotation(OntologyAnnotations.Table));
    }

    [Fact]
    public void Parse_HasManyAndBelongsTo_ProposeTheSameLink()
    {
        var renamed = OntologyMapEdits.Rename(Map, "CustMstr", "Customer");

        var many = OntologyCommands.Parse("Customer has many invoices", renamed).Proposal!;
        var belongs = OntologyCommands.Parse("each Invoice belongs to one Customer.", renamed).Proposal!;

        Assert.Equal("Each Invoice belongs to one Customer", many.Text);
        Assert.Equal(many.Text, belongs.Text);
        var linked = many.Apply(renamed);
        var link = Assert.Single(OntologyMapEdits.Links(linked));
        Assert.Equal(("Invoice", "customer", "Customer", false), (link.Thing, link.Name, link.Target, link.Confirmed));
        Assert.Equal("customer_id", linked.Slots["customer"].Annotation(OntologyAnnotations.Column));
        Assert.DoesNotContain("customer_id", linked.Slots.Keys);
    }

    [Fact]
    public void Parse_AliasesMeaningConfirmAndConfidential_ApplyToTheThing()
    {
        var document = Map;
        foreach (var sentence in new[] { "Invoice is also called bill, and receipt", "Invoice means one bill we sent", "confirm Invoice", "CustMstr.email is confidential" })
        {
            document = OntologyCommands.Parse(sentence, document).Proposal!.Apply(document);
        }

        Assert.Equal(["bill", "receipt"], document.Classes["Invoice"].Aliases);
        Assert.Equal("One bill we sent.", document.Classes["Invoice"].Description);
        Assert.True(document.Classes["Invoice"].IsConfirmed);
        Assert.True(ThingLook.IsConfidential("email", document.SlotOf("CustMstr", "email")!));
    }

    [Fact]
    public void LowerSensitivity_WritesTheLabelAndTheOverrideWithItsReason()
    {
        Assert.True(ThingLook.IsConfidential("email", Map.SlotOf("CustMstr", "email")!));

        var lowered = OntologyMapEdits.LowerSensitivity(Map, "CustMstr", "email", "  Only test data ");

        var slot = lowered.Slots["email"];
        Assert.Equal("internal", slot.Annotation(OntologyAnnotations.Sensitivity));
        var overridden = slot.Annotations[OntologyAnnotations.SensitivityOverride];
        Assert.Equal(("confidential", "Only test data"), (overridden.Entries["from"].Text, overridden.Entries["reason"].Text));
        Assert.False(ThingLook.IsConfidential("email", lowered.SlotOf("CustMstr", "email")!));
        Assert.Contains(OntologyValidator.Default.Validate(lowered), issue => issue.Code == IssueCodes.SensitivityLowered);

        var raised = OntologyMapEdits.MarkConfidential(lowered, "CustMstr", "email");
        Assert.False(raised.Slots["email"].Annotations.ContainsKey(OntologyAnnotations.SensitivityOverride));
        Assert.DoesNotContain(OntologyValidator.Default.Validate(raised), issue => issue.Code == IssueCodes.SensitivityLowered);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LowerSensitivity_NoReason_Refused(string reason) =>
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.LowerSensitivity(Map, "CustMstr", "email", reason));

    [Fact]
    public void LowerSensitivity_UnknownDetailOrLongReason_Refused()
    {
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.LowerSensitivity(Map, "CustMstr", "phone", "why"));
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.LowerSensitivity(Map, "CustMstr", "email", new string('x', 501)));
    }

    [Theory]
    [InlineData("", "Type a sentence")]
    [InlineData("call Nobody Somebody", "no thing called Nobody")]
    [InlineData("call Invoice CustMstr", "can't be a name")]
    [InlineData("Ghost has many Invoice", "no thing called Ghost")]
    [InlineData("each Invoice belongs to one Ghost", "no thing called Ghost")]
    [InlineData("Ghost is also called x", "no thing called Ghost")]
    [InlineData("Invoice is also called ,", "Give the other words")]
    [InlineData("Ghost means x", "no thing called Ghost")]
    [InlineData("confirm Ghost", "no thing called Ghost")]
    [InlineData("Ghost.email is confidential", "no thing called Ghost")]
    [InlineData("Invoice.email is confidential", "no detail called email")]
    [InlineData("make it pretty", "didn't understand")]
    public void Parse_NotUnderstood_SaysWhy(string sentence, string problem)
    {
        var (proposal, said) = OntologyCommands.Parse(sentence, Map);

        Assert.Null(proposal);
        Assert.Contains(problem, said, StringComparison.Ordinal);
    }

    [Fact]
    public void Examples_AllReadOnAMatchingMap()
    {
        var document = OntologyMapEdits.Rename(Map, "CustMstr", "Customer");
        document = document with { Classes = document.Classes.SetItem("Contract", new OntologyClass()) };

        Assert.All(OntologyCommands.Examples.Skip(1), example => Assert.NotNull(OntologyCommands.Parse(example, document).Proposal));
    }

    [Fact]
    public void ConfirmLink_RecordsTheMatchAndRejectTurnsItBackIntoADetail()
    {
        var (linked, link) = OntologyMapEdits.AddLink(Map, "Invoice", "CustMstr", LinkCardinality.Many, "customer_id");

        var confirmed = OntologyMapEdits.ConfirmLink(linked, "Invoice", link, 0.9712);
        var rejected = OntologyMapEdits.RejectLink(linked, "Invoice", link);

        var mapLink = Assert.Single(OntologyMapEdits.Links(confirmed));
        Assert.Equal((LinkCardinality.Many, true, 0.97), (mapLink.Cardinality, mapLink.Confirmed, mapLink.Match));
        Assert.Empty(OntologyMapEdits.Links(rejected));
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.ConfirmLink(Map, "Invoice", "nothing", null));
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.AddLink(Map, "Ghost", "Invoice", LinkCardinality.One, null));
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.AddLink(Map, "Invoice", "Ghost", LinkCardinality.One, null));
    }

    [Theory]
    [InlineData("invoices", "Invoice")]
    [InlineData("cust_mstr", "CustMstr")]
    [InlineData("custmstr", "CustMstr")]
    [InlineData("nothing", null)]
    public void FindThing_ByNameTableOrPlural(string word, string? thing) =>
        Assert.Equal(thing, OntologyMapEdits.FindThing(Map, word));

    private static readonly OntologyDocument Hr = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("hr.ontology.yaml")).Document!;

    [Fact]
    public void Why_NewCodes_HaveReasonsOfTheirOwn()
    {
        string[] codes = [IssueCodes.OntologyValuesOfWithoutTable, IssueCodes.OntologyValuesOfShape, IssueCodes.OntologyTitleInvalid, IssueCodes.OntologyIdentifierNotUnique, IssueCodes.OntologySelfLinkLoop];

        Assert.DoesNotContain(codes, code => OntologyWhy.Explain(code) == OntologyWhy.Explain("FCH9999"));
    }

    [Fact]
    public void LinkSentence_LinkWithATitle_SaysIt()
    {
        var links = OntologyMapEdits.Links(Hr);

        Assert.Equal(["Employee has one Designation", "Employee reports to one Employee"], links.Select(link => link.Sentence));
        Assert.Equal("Invoice belongs to many Customer", new MapLink("Invoice", "customer", "Customer", LinkCardinality.Many, true, null).Sentence);
    }

    [Fact]
    public void FindThing_ByTableName_FindsTheRowsNotAColumnThing()
    {
        // Designation comes first and lives on the same table, but it isn't what the table's rows are.
        var document = Hr with { Classes = OntologyMap.Of(("Designation", Hr.Classes["Designation"]), ("Person", Hr.Classes["Employee"])) };

        Assert.Equal("Person", OntologyMapEdits.FindThing(document, "Employees"));
    }

    [Theory]
    [InlineData("who reports to Priya Shah?")]
    [InlineData("list the designations")]
    [InlineData("the weather")]
    [InlineData("")]
    public void QuestionPreview_IsThePacksThingsLinksAndReads(string question)
    {
        var preview = QuestionPreview.Of(Hr, question);
        var pack = OntologyContextPackBuilder.Build(Hr, question);

        Assert.Equal(pack.Things, preview.Things);
        Assert.Equal(pack.Links, preview.Links);
        Assert.Equal(
            OntologyContextPackBuilder.Reads(Hr, pack.Things, null, Hr.Name, NeuRail.Core.Data.TableLimits.TextRows).Reads.Select(read => $"{read.Source}: {read.Statement}"), preview.Reads);
        Assert.Equal(Hr.Classes.Keys.Except(pack.Things), preview.NotUsed);
        Assert.DoesNotContain(preview.Reads, read => read.Contains("Priya", StringComparison.Ordinal));
    }

    [Fact]
    public void QuestionPreview_DraftNamed_IsListedNotLit()
    {
        var (withBlank, _) = OntologyMapEdits.AddBlankThing(Hr, "Department");
        var (drawn, link) = OntologyMapEdits.AddLink(withBlank, "Employee", "Employee", LinkCardinality.One, "first_name");

        var preview = QuestionPreview.Of(drawn, "which department is that employee in?");

        Assert.Equal(["Employee"], preview.Things);
        Assert.Equal([OntologySelection.OfThing("Department"), OntologySelection.OfLink("Employee", link)], preview.Drafts);
        Assert.DoesNotContain(preview.Links, each => each.Name == link);
        Assert.False(preview.NamedNothing);
    }

    [Fact]
    public void QuestionPreview_NothingNamed_SaysSo()
    {
        var preview = QuestionPreview.Of(Hr, "what is the weather");

        Assert.True(preview.NamedNothing);
        Assert.Equal(["Employee", "Designation"], preview.Things);
        Assert.Empty(preview.Drafts);
        Assert.Empty(QuestionPreview.Of(Map, "total invoices").Things);
    }

    [Fact]
    public void QuestionPreview_ConfidentialDetail_IsMasked() =>
        Assert.Equal(["Employee.salary"], QuestionPreview.Of(Hr, "average salary").Masked);

    [Fact]
    public void QuestionPreview_ColumnHiddenByALinkOrAnotherDetail_IsMasked()
    {
        var secret = (OntologySlot slot) => slot.WithAnnotation(OntologyAnnotations.Sensitivity, "confidential");
        var link = OntologyMapEdits.SetSlot(Hr, "Employee", "manager", secret);
        // A second detail on the salary's column says nothing itself; the read masks it all the same.
        var pay = Hr with
        {
            Classes = Hr.Classes.SetItem("Employee", Hr.Classes["Employee"] with { Slots = [.. Hr.Classes["Employee"].Slots, "pay_band"] }),
            Slots = Hr.Slots.SetItem("pay_band", new OntologySlot().WithAnnotation(OntologyAnnotations.Column, Hr.SlotOf("Employee", "salary")!.Annotation(OntologyAnnotations.Column) ?? "salary")),
        };

        Assert.Equal(["Employee.manager", "Employee.salary"], QuestionPreview.Of(link, "average salary").Masked.Order(StringComparer.Ordinal));
        Assert.Equal(["Employee.pay_band", "Employee.salary"], QuestionPreview.Of(pay, "average salary").Masked.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void QuestionPreview_FileWrittenAnotherWay_IsMasked()
    {
        var document = new OntologyDocument
        {
            Classes = OntologyMap.Of(("Pay", Thing("hr/pay.csv", "remark")), ("Slip", Thing("/HR\\pay.csv", "memo"))),
            Slots = OntologyMap.Of(
                ("remark", new OntologySlot().WithAnnotation(OntologyAnnotations.Column, "note")),
                ("memo", new OntologySlot().WithAnnotation(OntologyAnnotations.Column, "note").WithAnnotation(OntologyAnnotations.Sensitivity, "confidential"))),
        };

        Assert.Equal(["Pay.remark"], QuestionPreview.Of(document, "show the pay").Masked);

        static OntologyClass Thing(string table, string detail) =>
            new OntologyClass { Slots = [detail] }.WithAnnotation(OntologyAnnotations.Source, "$store:Data").WithAnnotation(OntologyAnnotations.Table, table);
    }

    [Fact]
    public void Parse_ALongRunOfSpaces_AnswersAtOnce()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var (proposal, problem) = OntologyCommands.Parse($"an employee reports{new string(' ', 50_000)}to", Hr);

        Assert.Null(proposal);
        Assert.NotNull(problem);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("an employee reports to one employee", "reports to", "Employee", false)]
    [InlineData("every employee is mentored by many employees", "is mentored by", "Employee", true)]
    [InlineData("Each Employee  sits   in a Department.", "sits in", "Department", false)]
    public void Parse_WordedLink_ProposesADraftLinkWithItsTitle(string sentence, string wording, string target, bool many)
    {
        var (document, _) = OntologyMapEdits.AddBlankThing(OntologyMapEdits.RejectLink(Hr, "Employee", "manager"), "Department");

        var after = OntologyCommands.Parse(sentence, document).Proposal!.Apply(document);

        var link = Assert.Single(OntologyMapEdits.Links(after), link => link.Title == wording);
        Assert.Equal(("Employee", target, many ? LinkCardinality.Many : LinkCardinality.One, false), (link.Thing, link.Target, link.Cardinality, link.Confirmed));
        Assert.Equal(OntologyMapEdits.Links(document).Count + 1, OntologyMapEdits.Links(after).Count);
    }

    [Fact]
    public void Parse_WordedLink_WordsTheOneThatHasNoWording()
    {
        var plain = OntologyMapEdits.SetSlot(Hr, "Employee", "manager", slot => slot with { Title = null });

        var proposal = OntologyCommands.Parse("an employee answers to an employee", plain).Proposal!;

        Assert.Equal("Say that each Employee answers to one Employee", proposal.Text);
        Assert.Equal("answers to", proposal.Apply(plain).SlotOf("Employee", "manager")!.Title);
        Assert.Equal(OntologyMapEdits.Links(plain).Count, OntologyMapEdits.Links(proposal.Apply(plain)).Count);
        Assert.Contains("says that already", OntologyCommands.Parse("an employee reports to an employee", Hr).Problem, StringComparison.Ordinal);
        Assert.Contains("made from a column", OntologyCommands.Parse("a designation belongs in an employee", Hr).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Identifies_ProposesTheId()
    {
        var none = OntologyMapEdits.SetIdentifier(Hr, "Employee", null);

        var proposal = OntologyCommands.Parse("EmpID identifies an Employee", none).Proposal!;

        Assert.Equal("emp_id is the ID of Employee", proposal.Text);
        Assert.True(proposal.Apply(none).SlotOf("Employee", "emp_id")!.Identifier);
        Assert.Equal("salary is the ID of Employee, in place of emp_id", OntologyCommands.Parse("salary identifies Employee", Hr).Proposal!.Text);
        Assert.Equal("Employee has no detail called shoe_size.", OntologyCommands.Parse("shoe_size identifies Employee", none).Problem);
    }

    [Theory]
    [InlineData("EmpID is also called staff number, badge")]
    [InlineData("Employee.emp_id is also called staff number, badge")]
    public void Parse_DetailIsAlsoCalled_AddsAnAliasToTheDetail(string sentence)
    {
        var after = OntologyCommands.Parse(sentence, Hr).Proposal!.Apply(Hr);

        Assert.Superset(new HashSet<string> { "staff number", "badge" }, after.SlotOf("Employee", "emp_id")!.Aliases.ToHashSet());
        Assert.Equal(Hr.Classes["Employee"], after.Classes["Employee"]);
    }

    [Fact]
    public void Parse_DetailOnSeveralThings_AsksWhich()
    {
        var document = OntologySerializer.Read("name: x\nclasses:\n  A: { slots: [code] }\n  B: { slots: [code] }\nslots:\n  code: {}\n").Document!;

        Assert.Equal("2 things have a detail called code. Say which, such as A.code.", OntologyCommands.Parse("code is also called number", document).Problem);
        Assert.NotNull(OntologyCommands.Parse("B.code is also called number", document).Proposal);
    }

    [Theory]
    [InlineData("make last_name a thing")]
    [InlineData("make Employee.LastName a thing")]
    public void Parse_MakeAThing_ProposesAThingFromTheColumn(string sentence)
    {
        var after = OntologyCommands.Parse(sentence, Hr).Proposal!.Apply(Hr);

        Assert.Equal("LastName", after.ValuesOf("LastName"));
        Assert.Contains("is a link already", OntologyCommands.Parse("make designation a thing", Hr).Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an Employee has many Designations", "Each Designation belongs to one Employee")]
    [InlineData("each Employee belongs to one Designation", "Each Employee belongs to one Designation")]
    [InlineData("Employee is also called worker", "Employee is also called worker")]
    [InlineData("rename Employee to Person", "Rename Employee to Person")]
    [InlineData("confirm Employee", "Confirm Employee")]
    [InlineData("Employee.salary is confidential", "Mark Employee.salary Confidential")]
    public void Parse_TodaysSentences_ReadAsBefore(string sentence, string text) =>
        Assert.Equal(text, OntologyCommands.Parse(sentence, Hr).Proposal!.Text);

    public static TheoryData<OntologySummaryDto?, HealthLevel?> Healths => new()
    {
        { Summary(things: 2), HealthLevel.Good },
        { Summary(things: 2, errors: 1), HealthLevel.Problem },
        { Summary(things: 0), HealthLevel.Attention },
        { Summary(things: 2, drafts: 2), HealthLevel.Attention },
        { Summary(things: 2, warnings: 3), HealthLevel.Attention },
        { null, HealthLevel.Problem },
    };

    [Theory]
    [MemberData(nameof(Healths))]
    public void Health_FromTheSummary(OntologySummaryDto? summary, HealthLevel? level)
    {
        var summaries = summary is null ? new Dictionary<string, OntologySummaryDto>() : new Dictionary<string, OntologySummaryDto> { ["Sales"] = summary };

        var health = OntologyHealth.Of("Sales", summaries);

        Assert.Equal(level, health!.Level);
        Assert.Contains("Sales", health.Text, StringComparison.Ordinal);
        Assert.Null(OntologyHealth.Of(null, summaries));
        Assert.Null(OntologyHealth.Of("Sales", null));
    }

    [Theory]
    [InlineData(IssueCodes.OntologySampleRuleBroken)]
    [InlineData(IssueCodes.OntologyLinkOverlapLow)]
    [InlineData(IssueCodes.OntologySampleUnreadable)]
    [InlineData(IssueCodes.OntologyUndefinedRange)]
    [InlineData(IssueCodes.OntologyValuesOfWithoutTable)]
    [InlineData(IssueCodes.OntologyValuesOfShape)]
    [InlineData(IssueCodes.OntologyTitleInvalid)]
    [InlineData(IssueCodes.OntologyIdentifierNotUnique)]
    [InlineData(IssueCodes.OntologySelfLinkLoop)]
    [InlineData("FCH9999")]
    [InlineData(null)]
    public void Why_ExplainsEveryCodeInPlainWords(string? code) =>
        Assert.False(string.IsNullOrWhiteSpace(OntologyWhy.Explain(code)));

    [Fact]
    public void ThingLook_IconsAndSourceNames()
    {
        Assert.NotEqual(ThingLook.Icon("Customer"), ThingLook.Icon("Zzz"));
        Assert.Equal("Data", ThingLook.SourceName("$store:Data"));
        Assert.Equal("Sales", ThingLook.SourceName("Sales"));
        Assert.Equal("No source", ThingLook.SourceName(null));
    }

    private static OntologySummaryDto Summary(int things, int drafts = 0, int errors = 0, int warnings = 0) =>
        new(Guid.NewGuid(), "Sales", null, things, drafts, false, DateTime.UtcNow, null, errors, warnings);
}
