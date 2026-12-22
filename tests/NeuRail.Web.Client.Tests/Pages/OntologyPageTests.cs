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
/// One ontology's editor (M11.2b): live problems with their places, the YAML/JSON switch, the warning naming the
/// workflows that use it, Compare with suggested with Reset per thing, Refresh suggestions and save over the version opened.
/// </summary>
public sealed class OntologyPageTests : ClientTestContext
{
    [Fact]
    public void Load_Ontology_ShowsItsTextAndNoProblems()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);

        var cut = RenderPage(ontology.Id);

        Assert.Equal(OntologySamples.Billing, cut.Find("#ontology-text").GetAttribute("value"));
        Assert.NotNull(cut.Find("#no-problems"));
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

        cut.WaitForAssertion(() => Assert.Contains(IssueCodes.OntologyUndefinedRange, cut.Find("#problems").TextContent, StringComparison.Ordinal));
        Assert.Contains("decimel", cut.Find(".backdrop .problem.error").TextContent, StringComparison.Ordinal);
        Assert.Contains("Line ", cut.Find("#problems .where").TextContent, StringComparison.Ordinal);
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
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#problems .problem.error")));

        await cut.InvokeAsync(() => cut.Find("#format-json").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

        Assert.Contains("Fix the errors first", cut.Find("#error").TextContent, StringComparison.Ordinal);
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
        cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Contains("Compare", StringComparison.Ordinal)).Click();

        cut.Find("#reset-Customer").Click();

        Assert.Contains("Drafted from customers.", cut.Find("#ontology-text").GetAttribute("value"), StringComparison.Ordinal);
        Assert.NotNull(cut.Find("#undo"));
        cut.WaitForAssertion(() => Assert.False(cut.Find("#save").HasAttribute("disabled")));
        cut.Find("#save").Click();
        cut.WaitForAssertion(() => Assert.Contains("UpdateOntology Billing|Yaml|1|thing Customer", Api.Calls));
    }

    [Fact]
    public void Compare_Undo_PutsTheTextBack()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing, OntologySamples.Suggested);
        var cut = RenderPage(ontology.Id);
        cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Contains("Compare", StringComparison.Ordinal)).Click();
        cut.Find("#reset-all").Click();

        cut.Find("#undo").Click();

        // Reset and undo go through MudButton's async handler, so the text can change after Click returns (Iteration 4 close).
        cut.WaitForAssertion(() => Assert.Equal(OntologySamples.Billing, cut.Find("#ontology-text").GetAttribute("value")));
        Assert.Empty(cut.FindAll("#undo"));
    }

    [Fact]
    public void Compare_NoSuggestions_ExplainsRefresh()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);

        cut.FindAll(".mud-tab").Single(tab => tab.TextContent.Contains("Compare", StringComparison.Ordinal)).Click();

        Assert.Contains("No suggestions yet.", cut.Find("#no-suggestions").TextContent, StringComparison.Ordinal);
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
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#reset-Customer")));
    }

    [Fact]
    public void Load_NotFound_ShowsTheMessage()
    {
        var cut = RenderPage(Api.NextId());

        Assert.Equal("Not found", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public void ViewToggle_Graph_ShowsTheGraphAndThePanel()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        var cut = RenderPage(ontology.Id);
        Assert.Empty(cut.FindAll(".graph-view"));

        cut.Find("#view-graph").Click();

        // The graph starts its module while it renders, so the next render can come a moment after the click.
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-node]")));
        Assert.Equal("The whole ontology", cut.Find("#panel-title").TextContent);
        Assert.NotNull(cut.Find("#map-command"));

        cut.Find("#view-map").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".graph-view")));
        Assert.NotEmpty(cut.FindAll(".card"));
    }

    [Fact]
    public void Load_ViewGraph_OpensTheGraph()
    {
        var ontology = Api.AddOntology("Billing", OntologySamples.Billing);
        Navigation.NavigateTo($"ontologies/{ontology.Id}?view=graph");

        var cut = RenderPage(ontology.Id);

        Assert.Equal("true", cut.Find("#view-graph").GetAttribute("aria-pressed"));
        Assert.NotEmpty(cut.FindAll("[data-node]"));
    }

    [Fact]
    public void Graph_TextEditedInThePanel_ChangesThePicture()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id);
        cut.Find("#view-graph").Click();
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
        cut.Find("#view-graph").Click();
        var graph = cut.FindComponent<Client.Ontologies.OntologyGraphView>();

        await cut.InvokeAsync(() => graph.Instance.NodeMoved("Employee", 480, 312));

        cut.WaitForAssertion(() => Assert.Equal((480d, 312d), (Api.SavedLayouts[^1].Things["Employee"].X, Api.SavedLayouts[^1].Things["Employee"].Y)));
    }

    [Fact]
    public async Task Layout_NeverMarksTheOntologyUnsaved_AndLeavingSavesIt()
    {
        var ontology = Api.AddOntology("Hr", OntologySamples.HrYaml);
        var cut = RenderPage(ontology.Id, TimeSpan.FromMinutes(10));
        cut.Find("#view-graph").Click();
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

        cut.Find("#view-graph").Click();

        Assert.Contains("left:660px;top:180px", cut.Find("[data-node='Employee']").GetAttribute("style"), StringComparison.Ordinal);
    }

    private static void Type(IRenderedComponent<OntologyPage> cut, string text) => cut.Find("#ontology-text").Input(text);

    // The samples live in "invoices": the workspace has that database, so the source check finds it.
    private IRenderedComponent<OntologyPage> RenderPage(Guid id, TimeSpan? layoutPause = null)
    {
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "invoices", CredentialDto.DatabaseKind, new Dictionary<string, string>(), true, true, FakeNeuRailApi.Now));
        if (Popovers is null)
        {
            Render<MudPopoverProvider>();
        }

        return Render<OntologyPage>(parameters => parameters.Add(page => page.Id, id).Add(page => page.LayoutPause, layoutPause ?? TimeSpan.FromSeconds(2)));
    }
}
