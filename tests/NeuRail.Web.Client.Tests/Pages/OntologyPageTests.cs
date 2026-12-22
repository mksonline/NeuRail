using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// One ontology's editor (M18.3): the graph with its panel, live problems with their places, the YAML and JSON switch, the
/// warning naming the workflows that use it, Undo and Redo, reading the sources again and save over the version opened.
/// </summary>
public sealed class OntologyPageTests : ClientTestContext
{
    [Fact]
    public void Load_Ontology_ShowsItsTextAndNoProblems()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);

        var cut = RenderPage(ontology.Id);

        Assert.Equal(OntologySamples.Billing, cut.Find("#ontology-text").GetAttribute("value"));
        Assert.Contains("Problems 0", cut.FindAll(".panel .mud-tab")[2].TextContent, StringComparison.Ordinal);
        Assert.Equal("true", cut.Find("#format-yaml").GetAttribute("aria-pressed"));
        Assert.True(cut.Find("#save").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("#in-use"));
    }

    [Fact]
    public void Load_UsedByWorkflows_WarnsBeforeSaving()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        Api.OntologyUsage[ontology.Id] = ["Reports · Monthly", "Reports · Weekly"];

        var cut = RenderPage(ontology.Id);

        Assert.Equal("Saving changes what these workflows read on their next run: Reports · Monthly, Reports · Weekly.", cut.Find("#in-use").TextContent.Trim());
    }

    [Fact]
    public void Type_TypoInARange_ListsAndUnderlinesFch7101()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);

        Type(cut, OntologySamples.Billing.Replace("range: decimal", "range: decimel", StringComparison.Ordinal));

        cut.WaitForAssertion(() => Assert.True(cut.Find("#save").HasAttribute("disabled")));
        OpenProblems(cut);
        cut.WaitForAssertion(() => Assert.Contains(IssueCodes.OntologyUndefinedRange, cut.Find("#panel-problems").TextContent, StringComparison.Ordinal));
        Assert.Contains("decimel", cut.Find(".backdrop .problem.error").TextContent, StringComparison.Ordinal);
        Assert.Contains("Line ", cut.Find("#panel-problems .where").TextContent, StringComparison.Ordinal);
        Assert.NotEmpty(cut.FindAll(".gutter .marked.error"));
        Assert.True(cut.Find("#save").HasAttribute("disabled"));
        Assert.Equal("Unsaved; fix the errors to save", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public void Switch_ToJsonAndBack_ShowsTheSameText()
    {
        var canonical = OntologySerializer.Write(OntologySerializer.Read(OntologySamples.Billing).Document!, OntologyFormat.Yaml);
        var ontology = Api.AddOntology("Billing", canonical);
        var cut = RenderPage(ontology.Id);

        cut.Find("#format-json").Click();

        Assert.StartsWith("{", cut.Find("#ontology-text").GetAttribute("value"), StringComparison.Ordinal);
        Assert.Equal("true", cut.Find("#format-json").GetAttribute("aria-pressed"));
        cut.Find("#format-yaml").Click();
        Assert.Equal(canonical, cut.Find("#ontology-text").GetAttribute("value"));
        Assert.True(cut.Find("#save").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Switch_TextDoesntRead_SaysToFixTheErrorsFirst()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);
        Type(cut, "classes: [unclosed");
        cut.WaitForAssertion(() => Assert.StartsWith("Unsaved; fix", cut.Find("#save-state").TextContent, StringComparison.Ordinal));

        await cut.InvokeAsync(() => cut.Find("#format-json").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

        Assert.Contains("Fix the errors first", cut.Find("#format-problem").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_Edited_SendsTheVersionOpenedAndShowsSaved()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);
        var edited = OntologySamples.Billing + "description: Our bills.\n";
        Type(cut, edited);
        cut.WaitForAssertion(() => Assert.False(cut.Find("#save").HasAttribute("disabled")));

        cut.Find("#save").Click();

        cut.WaitForAssertion(() => Assert.Contains("UpdateOntology Billing|Yaml|1|", Api.Calls));
        Assert.Equal(edited, Api.LastOntologySave!.Document);
        cut.WaitForAssertion(() => Assert.True(cut.Find("#save").HasAttribute("disabled")));
        Assert.StartsWith("Saved", cut.Find("#save-state").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_SomeoneSavedANewerVersion_SaysSo()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);
        Api.OntologyList[0] = Api.OntologyList[0] with { Version = 2 };
        Type(cut, OntologySamples.Billing + "description: Mine\n");
        cut.WaitForAssertion(() => Assert.False(cut.Find("#save").HasAttribute("disabled")));

        cut.Find("#save").Click();

        cut.WaitForAssertion(() => Assert.Contains("Someone saved a newer version", cut.Find("#error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Compare_WithSuggestions_ResetsAThingAndSavesTheResetLabel()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing, OntologySamples.Suggested);
        var cut = RenderPage(ontology.Id);
        cut.Find("#show-changes").Change(true);

        cut.Find("#reset-Customer").Click();

        cut.WaitForAssertion(() => Assert.False(cut.Find("#undo").HasAttribute("disabled")));
        cut.Find("#show-changes").Change(false);
        cut.WaitForAssertion(() => Assert.Contains("Drafted from customers.", cut.Find("#ontology-text").GetAttribute("value"), StringComparison.Ordinal));
        cut.WaitForAssertion(() => Assert.False(cut.Find("#save").HasAttribute("disabled")));
        cut.Find("#save").Click();
        cut.WaitForAssertion(() => Assert.Contains("UpdateOntology Billing|Yaml|1|thing Customer", Api.Calls));
    }

    [Fact]
    public void Compare_Undo_PutsTheTextBack()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing, OntologySamples.Suggested);
        var cut = RenderPage(ontology.Id);
        cut.Find("#show-changes").Change(true);
        cut.Find("#reset-Customer").Click();
        cut.WaitForAssertion(() => Assert.False(cut.Find("#undo").HasAttribute("disabled")));

        cut.Find("#undo").Click();
        cut.Find("#show-changes").Change(false);

        // Reset and undo go through MudButton's async handler, so the text can change after Click returns (Iteration 4 close).
        cut.WaitForAssertion(() => Assert.Equal(OntologySamples.Billing, cut.Find("#ontology-text").GetAttribute("value")));
        Assert.True(cut.Find("#undo").HasAttribute("disabled"));
    }

    [Fact]
    public void Compare_NoSuggestions_SaysToAddASource()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);

        cut.Find("#show-changes").Change(true);

        Assert.Contains("hasn't read a source yet", cut.Find("#no-suggestions").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_PicksADatabase_StoresTheSuggestionsAndShowsTheComparison()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        Api.RefreshedSuggestion = OntologySamples.Suggested;
        var dialogs = RenderHosts();
        var cut = RenderPage(ontology.Id);

        cut.Find("#refresh").Click();
        dialogs.WaitForAssertion(() => Assert.Single(dialogs.FindComponents<MudCheckBox<bool>>()));
        var box = dialogs.FindComponent<MudCheckBox<bool>>();
        Assert.Equal("invoices", box.Instance.Label);
        await dialogs.InvokeAsync(() => box.Instance.ValueChanged.InvokeAsync(true));
        dialogs.Find("#refresh-run").Click();

        cut.WaitForAssertion(() => Assert.Contains("RefreshOntologySuggestions invoices", Api.Calls));
        cut.Find("#show-changes").Change(true);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#reset-Customer")));
    }

    [Fact]
    public void Load_NotFound_ShowsTheMessage()
    {
        var cut = RenderPage(Api.NextId());

        Assert.Equal("Not found", cut.Find("#error").TextContent.Trim());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?view=map")]
    [InlineData("?view=graph")]
    public void View_MapOrGraph_OpensTheGraph(string query)
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);

        var cut = RenderPage(ontology.Id, query: query);

        Assert.NotEmpty(cut.FindAll("[data-node]"));
        Assert.Equal("The whole ontology", cut.Find("#panel-title").TextContent);
        Assert.Equal("Billing", cut.Find("#page-name").TextContent);
        Assert.NotNull(cut.Find("#map-command"));
        Assert.DoesNotContain("wide", cut.Find(".graph-bench").ClassList);
        Assert.Empty(cut.FindAll("#ontology-text"));
    }

    [Fact]
    public void View_Text_OpensTheTextTabWide()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);

        var cut = RenderPage(ontology.Id);

        Assert.NotNull(cut.Find("#ontology-text"));
        Assert.Contains("wide", cut.Find(".graph-bench").ClassList);
        cut.Find("#panel-wide").Click();
        cut.WaitForAssertion(() => Assert.DoesNotContain("wide", cut.Find(".graph-bench").ClassList));
    }

    [Fact]
    public async Task Undo_Redo_ButtonsAndShortcuts()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, query: string.Empty);
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();
        await cut.InvokeAsync(() => graph.Instance.NodeClicked("Employee"));
        cut.Find("#thing-name").Change("Person");
        cut.WaitForAssertion(() => Assert.Equal("Undo: Rename Employee to Person", cut.Find("#undo").GetAttribute("aria-label")));
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);

        cut.Find("#undo").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Employee']")));
        Assert.True(cut.Find("#undo").HasAttribute("disabled"));
        cut.Find("#redo").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Person']")));

        var shortcuts = cut.FindComponents<Client.Components.CommandShortcut>();
        Assert.Equal([("z", false), ("z", true)], shortcuts.Select(shortcut => (shortcut.Instance.Key, shortcut.Instance.Shift)));
        Assert.All(shortcuts, shortcut => Assert.True(shortcut.Instance.LeavesTyping));
        await cut.InvokeAsync(shortcuts[0].Instance.PressedAsync);
        Assert.NotNull(cut.Find("[data-node='Employee']"));
        await cut.InvokeAsync(shortcuts[1].Instance.PressedAsync);
        Assert.NotNull(cut.Find("[data-node='Person']"));
    }

    [Fact]
    public async Task Save_AfterEdits_SendsTheDocumentAndKeepsThePicture()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, query: string.Empty);
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();
        await cut.InvokeAsync(() => graph.Instance.NodeMoved("Employee", 480, 312));
        await cut.InvokeAsync(() => graph.Instance.NodeClicked("Employee"));
        cut.Find("#thing-name").Change("Person");
        cut.WaitForAssertion(() => Assert.False(cut.Find("#save").HasAttribute("disabled")));

        cut.Find("#save").Click();

        cut.WaitForAssertion(() => Assert.StartsWith("Saved", cut.Find("#save-state").TextContent, StringComparison.Ordinal));
        Assert.Contains("Person", OntologySerializer.Read(Api.LastOntologySave!.Document).Document!.Classes.Keys);
        Assert.Contains("left:420px;top:252px", cut.Find("[data-node='Person']").GetAttribute("style"), StringComparison.Ordinal);
        Assert.Equal("Person", cut.Find("#panel-title").TextContent);
        Assert.False(cut.Find("#undo").HasAttribute("disabled"));
    }

    [Fact]
    public void NameAndDescription_ChangedInThePanel_AreSaved()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, query: string.Empty);

        cut.Find("#ontology-name").Change("no/slash");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.Find("#ontology-name-problem").TextContent));
        cut.Find("#ontology-name").Change("People");
        cut.Find("#ontology-description").Change("Who works here.");
        cut.WaitForAssertion(() => Assert.Equal("Who works here.", cut.Find("#page-description").TextContent));
        Assert.Equal("People", cut.Find("#page-name").TextContent);
        cut.Find("#save").Click();

        cut.WaitForAssertion(() => Assert.Equal(("People", "Who works here."), (Api.LastOntologySave?.Name, Api.LastOntologySave?.Description)));
    }

    [Fact]
    public async Task Demo_RenameByTyping_DrawALink_ConfirmWith97Percent_ThenPeek()
    {
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id, query: string.Empty);
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();

        // Drafts appear as circles.
        Assert.Contains("draft", cut.Find("[data-node='CustMstr']").ClassList);

        // Edit by typing: the fixed grammar proposes, Apply changes the graph.
        cut.Find("#map-command").Input("call cust_mstr Customer");
        cut.Find("#map-command").KeyDown("Enter");
        cut.WaitForAssertion(() => Assert.Contains("Rename CustMstr to Customer", cut.Find("#proposals").TextContent, StringComparison.Ordinal));
        cut.FindAll("#proposals button").First(button => button.TextContent.Trim() == "Apply").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-node='Customer']")));

        // Draw Invoice to Customer: the panel shows the draft link with the guessed detail, and no words typed for it yet.
        await cut.InvokeAsync(() => graph.Instance.LinkDrawn("Invoice", "Customer"));
        cut.WaitForAssertion(() => Assert.Contains("customer_id", cut.Find("#link-match-on").TextContent, StringComparison.Ordinal));
        Assert.Equal("Invoice", cut.Find("#link-from").TextContent);

        // Check the match on real data: 97 of 100 invoices find their customer.
        Api.SampleReport = new OntologySampleReport(
            [new OntologyLinkMatch("Invoice", "customer", "Customer", 100, 97, [new("customer", "4"), new("email", OntologyPeekCell.Mask, NeuRail.Core.Data.Sensitivity.Confidential)])], []);
        cut.Find("#link-check").Click();
        cut.WaitForAssertion(() => Assert.Contains("97% match: 97 of 100 Invoice rows find their Customer", cut.Find("#link-measure").TextContent, StringComparison.Ordinal));
        Assert.Contains("email ••••", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);
        Assert.Contains("customer_id", Api.LastSample!.Document, StringComparison.Ordinal);
        cut.WaitForAssertion(() => Assert.Equal("Confirm with 97% match", cut.Find("#link-confirm").TextContent.Trim()));

        cut.Find("#link-confirm").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-confirm")));
        cut.Find("#save").Click();
        cut.WaitForAssertion(() => Assert.NotNull(Api.LastOntologySave));
        var saved = OntologySerializer.Read(Api.LastOntologySave!.Document).Document!;
        Assert.Equal(("Customer", "confirmed", "0.97"), (saved.Slots["customer"].Range, saved.Slots["customer"].Annotation(OntologyAnnotations.Status), saved.Slots["customer"].Annotation(OntologyAnnotations.Match)));

        // Peek: Confidential details masked.
        Api.Peeks["Customer"] = new OntologyPeek("Customer", [[new("name", "Acme"), new("email", OntologyPeekCell.Mask, NeuRail.Core.Data.Sensitivity.Confidential)]]);
        cut.Find("#link-to").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#thing-peek")));
        cut.Find("#thing-peek").Click();
        cut.WaitForAssertion(() => Assert.Contains("Acme", cut.Find("#thing-rows").TextContent, StringComparison.Ordinal));
        Assert.Equal(OntologyPeekCell.Mask, cut.Find("#thing-rows td.masked").TextContent);
    }

    [Fact]
    public async Task CheckOnData_ThenMatchedOnAnotherColumn_ForgetsTheOldMatch()
    {
        Api.SampleReport = new OntologySampleReport([new OntologyLinkMatch("Employee", "manager", "Employee", 12, 11)], [])
        {
            Values = [new OntologyValueCount("Designation", "Designation", 4, false)],
        };
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, query: string.Empty);
        cut.Find("#overview-check").Click();
        cut.WaitForAssertion(() => Assert.Contains("4 values", cut.Find("[data-node='Designation']").TextContent, StringComparison.Ordinal));
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();
        await cut.InvokeAsync(() => graph.Instance.LinkClicked(cut.FindAll("g[data-link]").Single(link => link.GetAttribute("data-from") == link.GetAttribute("data-to")).GetAttribute("data-link")!));
        cut.WaitForAssertion(() => Assert.Contains("11 of 12", cut.Find("#link-measure").TextContent, StringComparison.Ordinal));

        cut.Find("#link-wording").Change("answers to");
        cut.WaitForAssertion(() => Assert.Contains("answers to", cut.Find("#link-sentence").TextContent, StringComparison.Ordinal));
        Assert.Contains("11 of 12", cut.Find("#link-measure").TextContent, StringComparison.Ordinal);
        cut.Find("#link-match").Change("last_name");

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#link-unmeasured")));
        Assert.Contains("4 values", cut.Find("[data-node='Designation']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_CheckAsSarifOrJson_AreDownloadLinks()
    {
        RenderHosts();
        var ontology = Api.AddOntology("Sales", OntologySamples.Map);
        var cut = RenderPage(ontology.Id, query: string.Empty);

        cut.Find("#export button").Click();

        cut.WaitForAssertion(() => Assert.Equal($"api/v1/ontologies/{ontology.Id}/check-report?format=sarif", Popovers.Find("#export-sarif").GetAttribute("href")));
        Assert.Equal($"api/v1/ontologies/{ontology.Id}/check-report?format=json", Popovers.Find("#export-check-json").GetAttribute("href"));
        Assert.True(Popovers.Find("#export-sarif").HasAttribute("download"));
    }

    [Fact]
    public void Graph_TextEditedInThePanel_ChangesThePicture()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id);
        cut.FindAll(".panel .mud-tab")[1].Click();

        Type(cut, OntologySamples.HrYaml.Replace("title: reports to", "title: answers to", StringComparison.Ordinal));

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("[data-chip]"), chip => chip.TextContent.Contains("answers to", StringComparison.Ordinal)));
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public async Task Layout_Moved_IsSavedAfterAPause()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, TimeSpan.FromMilliseconds(20));
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();

        await cut.InvokeAsync(() => graph.Instance.NodeMoved("Employee", 480, 312));

        // Saving the picture renders nothing, so this waits for the call and not for a render.
        for (var waited = 0; Api.SavedLayouts.Count == 0 && waited < 500; waited++)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.Equal((480d, 312d), (Api.SavedLayouts[^1].Things["Employee"].X, Api.SavedLayouts[^1].Things["Employee"].Y));
    }

    [Fact]
    public async Task Layout_NeverMarksTheOntologyUnsaved_AndLeavingSavesIt()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, TimeSpan.FromMinutes(10));
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();

        var moving = cut.InvokeAsync(() => graph.Instance.NodeMoved("Employee", 480, 312));

        cut.WaitForAssertion(() => Assert.Contains("left:420px", cut.Find("[data-node='Employee']").GetAttribute("style"), StringComparison.Ordinal));
        Assert.True(cut.Find("#save").HasAttribute("disabled"));
        Assert.StartsWith("Saved", cut.Find("#save-state").TextContent, StringComparison.Ordinal);
        Assert.Empty(Api.SavedLayouts);

        await DisposeComponentsAsync();
        await moving;

        Assert.Equal(480, Assert.Single(Api.SavedLayouts).Things["Employee"].X);
    }

    [Fact]
    public void Layout_Saved_OpensAsItWas()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        Api.OntologyList[^1] = ontology with { Layout = OntologyLayout.Empty.With("Employee", new ThingPlace(720, 240, 3)).Write() };
        var cut = RenderPage(ontology.Id);


        Assert.Contains("left:660px;top:180px", cut.Find("[data-node='Employee']").GetAttribute("style"), StringComparison.Ordinal);
    }

    private static void OpenProblems(IRenderedComponent<OntologyPage> cut) => cut.FindAll(".panel .mud-tab")[2].Click();

    private static void Type(IRenderedComponent<OntologyPage> cut, string text) => cut.Find("#ontology-text").Input(text);

    // Most of these are about the text, so the page opens on it. The samples live in "invoices": the workspace has that database, so the source check finds it.
    private IRenderedComponent<OntologyPage> RenderPage(Guid id, TimeSpan? layoutPause = null, string query = "?view=text")
    {
        Navigation.NavigateTo($"ontologies/{id}{query}");
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "invoices", CredentialDto.DatabaseKind, new Dictionary<string, string>(), true, true, FakeNeuRailApi.Now));
        if (Popovers is null)
        {
            Render<MudPopoverProvider>();
        }

        return Render<OntologyPage>(parameters => parameters.Add(page => page.Id, id).Add(page => page.LayoutPause, layoutPause ?? TimeSpan.FromSeconds(2)));
    }
}
