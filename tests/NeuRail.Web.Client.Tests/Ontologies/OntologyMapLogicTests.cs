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

        var confirmed = OntologyMapEdits.ConfirmLink(linked, link, 0.9712);
        var rejected = OntologyMapEdits.RejectLink(linked, link);

        var mapLink = Assert.Single(OntologyMapEdits.Links(confirmed));
        Assert.Equal((LinkCardinality.Many, true, 0.97), (mapLink.Cardinality, mapLink.Confirmed, mapLink.Match));
        Assert.Empty(OntologyMapEdits.Links(rejected));
        Assert.Throws<ArgumentException>(() => OntologyMapEdits.ConfirmLink(Map, "nothing", null));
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

    [Fact]
    public void Layout_SameSourceStacksAndCurvesJoinCards()
    {
        var (linked, _) = OntologyMapEdits.AddLink(Map, "Invoice", "CustMstr", LinkCardinality.One, null);

        var cards = MapLayout.Cards(linked);
        var curves = MapLayout.Curves(OntologyMapEdits.Links(linked), cards);

        Assert.Equal(cards[0].X, cards[1].X);
        Assert.True(cards[1].Y > cards[0].Y + MapCard.Height);
        Assert.Equal(cards[0].Hue, cards[1].Hue);
        Assert.StartsWith("M", Assert.Single(curves).Path, StringComparison.Ordinal);
        Assert.True(cards[0].Contains(cards[0].X + 10, cards[0].Y + 10));
        Assert.Equal((640, 320), MapLayout.Size([]));
        Assert.StartsWith("M", MapLayout.Path(300, 10, 10, 200), StringComparison.Ordinal);
    }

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
        Assert.Equal(["Person"], QuestionPreview.Of(document, "how many employees").Things);
    }

    [Fact]
    public void QuestionPreview_NamesThingsSourcesAndUnconfirmedLinks()
    {
        var (linked, _) = OntologyMapEdits.AddLink(Map, "Invoice", "CustMstr", LinkCardinality.One, null);

        var preview = QuestionPreview.Of(linked, "total invoices per cust_mstr email?");
        var nothing = QuestionPreview.Of(linked, "the weather");

        Assert.Equal(["CustMstr", "Invoice"], preview.Things);
        Assert.Equal(["Sales"], preview.Sources);
        Assert.Empty(preview.Links);
        Assert.Single(preview.Unconfirmed);
        Assert.Empty(nothing.Things);
    }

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
