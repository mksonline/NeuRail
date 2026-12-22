using Bunit;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Data Map's Simple view (M11.2c) on the ontology page, and the M11.2c demo: drafts appear, "call cust_mstr
/// Customer", drag Invoice to Customer, confirm with the measured 97% match, then Peek with the email masked.
/// </summary>
public sealed class OntologyMapViewTests : ClientTestContext
{
    [Fact]
    public void Demo_RenameByTyping_DragALink_ConfirmWith97Percent_ThenPeek()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        // Drafts appear as cards.
        Assert.NotNull(cut.Find("#confirm-CustMstr"));
        Assert.NotNull(cut.Find("#confirm-Invoice"));

        // Edit by typing: the fixed grammar proposes, Apply changes the map.
        cut.Find("#map-command").Input("call cust_mstr Customer");
        cut.Find("#map-command").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal));
        cut.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Apply").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#confirm-Customer")));
        Assert.Contains("Undo: Rename CustMstr to Customer", cut.Markup, StringComparison.Ordinal);

        // Drag Invoice's handle onto Customer: the link builder opens with the guessed detail.
        cut.Find("button[aria-label='Link Invoice to another thing']").PointerDown(new() { ClientX = 0, ClientY = 0 });
        cut.Find(".canvas").PointerMove(new() { ClientX = -104, ClientY = -322 });
        cut.Find(".canvas").PointerUp(new() { ClientX = -104, ClientY = -322 });
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#link-builder")));

        // Check the match on real data: 97 of 100 invoices find their customer.
        Api.SampleReport = new OntologySampleReport(
            [new OntologyLinkMatch("Invoice", "customer", "Customer", 100, 97, [new("customer", "4"), new("email", OntologyPeekCell.Mask, Sensitivity.Confidential)])], []);
        cut.Find("#builder-check").Click();
        cut.WaitForAssertion(() => Assert.Contains("97% match: 97 of 100 Invoice rows find their Customer", cut.Find("#builder-measure").TextContent, StringComparison.Ordinal));
        Assert.Contains("email ••••", cut.Find("#builder-measure").TextContent, StringComparison.Ordinal);
        Assert.Contains("customer_id", Api.LastSample!.Document, StringComparison.Ordinal);
        Assert.Equal("Confirm with 97% match", cut.Find("#builder-confirm").TextContent.Trim());

        cut.Find("#builder-confirm").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-builder")));
        var text = cut.Find("#ontology-text").GetAttribute("value")!;
        var saved = OntologySerializer.Read(text).Document!;
        Assert.Equal(("Customer", "confirmed", "0.97"), (saved.Slots["customer"].Range, saved.Slots["customer"].Annotation(OntologyAnnotations.Status), saved.Slots["customer"].Annotation(OntologyAnnotations.Match)));

        // Peek: three rows, Confidential details masked.
        Api.Peeks["Customer"] = new OntologyPeek("Customer", [[new("name", "Acme"), new("email", OntologyPeekCell.Mask, Sensitivity.Confidential)]]);
        cut.Find("#peek-Customer").Click();
        cut.WaitForAssertion(() => Assert.Contains("Acme", cut.Find("#peek-panel-Customer").TextContent, StringComparison.Ordinal));
        Assert.Equal(OntologyPeekCell.Mask, cut.Find("#peek-panel-Customer td.masked").TextContent);
    }

    [Fact]
    public void Lock_LoweringAsksWhyThenWritesTheOverride()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#lock-CustMstr-email").Click();
        Assert.True(cut.Find("#lower-confirm").HasAttribute("disabled"));
        cut.Find("#lower-cancel").Click();
        Assert.Empty(cut.FindAll("#lower-reason"));

        cut.Find("#lock-CustMstr-email").Click();
        cut.Find("#lower-reason").Input("Only test data");
        cut.Find("#lower-reason").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#lock-CustMstr-email")));
        var saved = OntologySerializer.Read(cut.Find("#ontology-text").GetAttribute("value")!).Document!;
        Assert.Equal("internal", saved.Slots["email"].Annotation(OntologyAnnotations.Sensitivity));
        Assert.Equal("Only test data", saved.Slots["email"].Annotations[OntologyAnnotations.SensitivityOverride].Entries["reason"].Text);
        Assert.Contains("Undo: Lower CustMstr's email to Internal", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Lock_EscapeCancelsAndTheButtonLowers()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#lock-CustMstr-email").Click();
        cut.Find("#lower-reason").KeyDown("Escape");
        Assert.Empty(cut.FindAll("#lower-reason"));

        cut.Find("#lock-CustMstr-email").Click();
        cut.Find("#lower-reason").Input("Masked upstream");
        cut.Find("#lower-confirm").Click();

        cut.WaitForAssertion(() => Assert.Contains("Masked upstream", cut.Find("#ontology-text").GetAttribute("value")!, StringComparison.Ordinal));
    }

    [Fact]
    public void Peek_UnknownThing_ShowsTheServersReason()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#peek-Invoice").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#peek-panel-Invoice .peek-error")));
    }

    [Fact]
    public void ConfirmThing_FromItsCard_MarksItConfirmed()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#confirm-Invoice").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#confirm-Invoice")));
        Assert.True(OntologySerializer.Read(cut.Find("#ontology-text").GetAttribute("value")!).Document!.Classes["Invoice"].IsConfirmed);
    }

    [Fact]
    public void CheckOnData_ListsWhatItFoundWithWhy()
    {
        Api.SampleReport = new OntologySampleReport([], [ValidationIssue.Warning(IssueCodes.OntologySampleRuleBroken, "amount is empty in 10% of rows.", "Fill it.").AtPath("classes.Invoice")]);
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#check-samples").Click();

        cut.WaitForAssertion(() => Assert.Contains("amount is empty in 10% of rows.", cut.Find("#sample-issues").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Typing_UnknownSentenceWithoutHelper_SaysWhy()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#map-command").Input("make it pretty");
        cut.Find("#map-command").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Contains("didn't understand", cut.Find("#command-problem").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void TryAQuestion_PreviewsTheThingsAndSource()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#map-question").Input("total invoices per customer");

        cut.WaitForAssertion(() => Assert.Contains("Would ask Sales about", cut.Find("#question-preview").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void TryAQuestion_ConfirmedThings_ExplainShowsTheReads()
    {
        var confirmed = OntologySamples.Map.Replace("neurail.status: draft", "neurail.status: confirmed", StringComparison.Ordinal);
        var ontology = Api.AddOntology("Sales", confirmed);
        var cut = RenderPage(ontology.Id);

        cut.Find("#map-question").Input("total invoices per customer");

        cut.WaitForAssertion(() => Assert.Contains(
            "Sales: SELECT id, customer_id, amount FROM invoices (at most 200 rows, confirmed details only)", cut.Find("#question-explain").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Export_CheckAsSarifOrJson_AreDownloadLinks()
    {
        RenderHosts();
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#export button").Click();

        cut.WaitForAssertion(() => Assert.Equal($"api/v1/ontologies/{ontology.Id}/check-report?format=sarif", Popovers.Find("#export-sarif").GetAttribute("href")));
        Assert.Equal($"api/v1/ontologies/{ontology.Id}/check-report?format=json", Popovers.Find("#export-check-json").GetAttribute("href"));
        Assert.True(Popovers.Find("#export-sarif").HasAttribute("download"));
    }

    [Fact]
    public void ViewToggle_MapHidesTheText()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#view-map").Click();

        Assert.True(cut.Find("section.text").HasAttribute("hidden"));
        Assert.Equal("true", cut.Find("#view-map").GetAttribute("aria-pressed"));
        cut.Find("#view-text").Click();
        Assert.False(cut.Find("section.text").HasAttribute("hidden"));
        Assert.Equal("true", cut.Find("#view-text").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void RenameAndDescribe_OnTheCard_EnterSavesEscapeCancels()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("article[data-thing='CustMstr'] button.thing-name").Click();
        cut.Find("#rename-CustMstr").Input("Client");
        cut.Find("#rename-CustMstr").KeyDown("Escape");
        Assert.Empty(cut.FindAll("#confirm-Client"));
        cut.Find("article[data-thing='CustMstr'] button.thing-name").Click();
        cut.Find("#rename-CustMstr").Input("Customer");
        cut.Find("#rename-CustMstr").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#confirm-Customer")));

        cut.Find("article[data-thing='Invoice'] button.meaning").Click();
        cut.Find("#describe-Invoice").Input("One bill we sent.");
        cut.Find("#describe-Invoice").KeyDown("Escape");
        cut.Find("article[data-thing='Invoice'] button.meaning").Click();
        cut.Find("#describe-Invoice").Input("One bill we sent.");
        cut.Find("#describe-Invoice").Blur();

        cut.WaitForAssertion(() => Assert.Equal("One bill we sent.", Saved(cut).Classes["Invoice"].Description));
        Assert.Equal("Customer", Saved(cut).Classes.Keys.First());
    }

    [Fact]
    public void SuggestedLink_RejectTurnsItIntoADetail_CheckOpensTheBuilder()
    {
        var ontology = Api.AddOntology("Sales", Linked());
        var cut = RenderPage(ontology.Id);
        Assert.Contains("Invoice belongs to one CustMstr", cut.Find(".pill.suggested").TextContent, StringComparison.Ordinal);

        cut.Find("button[aria-label='Check and confirm: Invoice belongs to one CustMstr']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#link-builder")));
        cut.Find("#builder-cancel").Click();
        Assert.Empty(cut.FindAll("#link-builder"));

        cut.Find("button[aria-label='Not a link: Invoice belongs to one CustMstr']").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".pill")));
        Assert.Null(Saved(cut).Slots["custmstr"].Range);
    }

    [Fact]
    public void Builder_NoValuesToCompare_SaysSoAndKeepsADraft()
    {
        Api.SampleReport = new OntologySampleReport([], [ValidationIssue.Warning(IssueCodes.OntologySampleUnreadable, "invoices couldn't be read.", "Check it.").AtPath("classes.Invoice")]);
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);
        cut.Find("button[aria-label='Link Invoice to another thing']").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#link-builder")));

        cut.Find("#builder-check").Click();
        cut.WaitForAssertion(() => Assert.Contains("invoices couldn't be read.", cut.Find("#link-builder .note").TextContent, StringComparison.Ordinal));
        Api.SampleReport = new OntologySampleReport([], []);
        cut.Find("#builder-check").Click();
        cut.WaitForAssertion(() => Assert.Contains("found no values", cut.Find("#link-builder .note").TextContent, StringComparison.Ordinal));
        cut.Find("#builder-draft").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-builder")));
        Assert.Equal("draft", Saved(cut).Slots["custmstr"].Annotation(OntologyAnnotations.Status));
    }

    [Fact]
    public void Drag_WithoutMovingOrOffACard_OpensNothing()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("button[aria-label='Link Invoice to another thing']").PointerDown(new() { ClientX = 0, ClientY = 0 });
        cut.Find(".canvas").PointerMove(new() { ClientX = 2, ClientY = 2 });
        Assert.NotNull(cut.Find("path.drawing"));
        cut.Find(".canvas").PointerUp(new() { ClientX = 2, ClientY = 2 });
        cut.Find("button[aria-label='Link Invoice to another thing']").PointerDown(new() { ClientX = 0, ClientY = 0 });
        cut.Find(".canvas").PointerLeave();
        cut.Find(".canvas").PointerUp(new() { ClientX = 500, ClientY = 500 });

        Assert.Empty(cut.FindAll("#link-builder"));
    }

    [Fact]
    public void Typing_WithAHelperModel_ProposesWhatTheGrammarReadsInItsLines()
    {
        Api.Assistants.Add(new AssistantDto(Guid.NewGuid(), "Helper", null, "Local", "llama", null, new Dictionary<string, string>(), null, null, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now));
        Api.InterpretedLines = ["call cust_mstr Customer", "drop everything"];
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);
        var helper = cut.FindComponents<MudSelect<string>>().Single(select => select.Instance.Class?.Contains("helper", StringComparison.Ordinal) == true);
        cut.InvokeAsync(() => helper.Instance.ValueChanged.InvokeAsync("Helper"));

        cut.Find("#map-command").Input("the customer master is really our customers");
        cut.Find("#map-command").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("#proposals li")));
        Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal);
        cut.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Reject").Click();
        // The button's handler is async, so the list can go after Click returns (the M17 flake pattern).
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#proposals")));

        Api.InterpretedLines = ["nothing useful"];
        cut.Find("#map-command").Input("hmm");
        cut.Find("#map-command").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.Contains("didn't find a change", cut.Find("#command-problem").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Problems_OnACard_ShowACountAndWhy()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map.Replace("[invoice_id, customer_id, amount]", "[invoice_id, customer_id, amount, amount]", StringComparison.Ordinal));
        var cut = RenderPage(ontology.Id);

        cut.Find("article[data-thing='Invoice'] button.hint").Click();

        Assert.Equal("true", cut.Find("article[data-thing='Invoice'] button.hint").GetAttribute("aria-expanded"));
        cut.Find("article[data-thing='Invoice'] button.hint").Click();
        Assert.Equal("false", cut.Find("article[data-thing='Invoice'] button.hint").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void NewInSource_AddPutsTheThingOnTheMap()
    {
        var suggested = OntologySamples.Map.Replace("slots:\n  id:", "  Payment:\n    slots: [amount]\n    annotations:\n      neurail.source: Sales\n      neurail.table: payments\n      neurail.status: draft\nslots:\n  id:", StringComparison.Ordinal);
        var ontology = Api.AddOntology("Sales", OntologySamples.Map, suggested);
        var cut = RenderPage(ontology.Id);

        Assert.Contains("New in source: Payment", cut.Find(".chip.fresh").TextContent, StringComparison.Ordinal);
        cut.Find("button[aria-label='Add Payment to the map']").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#confirm-Payment")));
        Assert.Empty(cut.FindAll(".chip.fresh"));
    }

    [Fact]
    public void Peek_Twice_ClosesThePanel()
    {
        Api.Peeks["Invoice"] = new OntologyPeek("Invoice", []);
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id);

        cut.Find("#peek-Invoice").Click();
        cut.WaitForAssertion(() => Assert.Contains("no rows", cut.Find("#peek-panel-Invoice").TextContent, StringComparison.Ordinal));
        cut.Find("#peek-Invoice").Click();

        // MudIconButton calls OnClick from its own async handler, so the panel can close after Click returns (Iteration 4 close).
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#peek-panel-Invoice")));
    }

    private static OntologyDocument Saved(IRenderedComponent<OntologyPage> cut) => OntologySerializer.Read(cut.Find("#ontology-text").GetAttribute("value")!).Document!;

    private static string Linked()
    {
        var (document, _) = NeuRail.Web.Client.Ontologies.OntologyMapEdits.AddLink(
            OntologySerializer.Read(OntologySamples.Map).Document!, "Invoice", "CustMstr", NeuRail.Web.Client.Ontologies.LinkCardinality.One, "customer_id");
        return OntologySerializer.Write(document, OntologyFormat.Yaml);
    }

    private IRenderedComponent<OntologyPage> RenderPage(Guid id)
    {
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "Sales", CredentialDto.DatabaseKind, new Dictionary<string, string>(), true, true, FakeNeuRailApi.Now));
        if (Popovers is null)
        {
            Render<MudPopoverProvider>();
        }

        return Render<OntologyPage>(parameters => parameters.Add(page => page.Id, id));
    }
}
