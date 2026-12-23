using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>What the graph and its panel do together on the page (M18.4): suggestions accepted and dismissed, and a question tried.</summary>
public sealed class OntologyPagePlayTests : ClientTestContext
{
    private static readonly OntologySuggestion Id = new(OntologySuggestionKind.Identifier, "Employee", "EmpID", null, 60, 60, 0);
    private static readonly OntologySuggestion Link = new(OntologySuggestionKind.Link, "Employee", "MgrID", "Employee", 59, 9, 59) { NeedsIdentifier = "EmpID" };
    private static readonly OntologySuggestion Thing = new(OntologySuggestionKind.ThingFromColumn, "Employee", "Designation", null, 60, 6, 0);

    [Theory]
    [InlineData("EmpID is different")]
    [InlineData("Designation has 6 values")]
    [InlineData("59 of 59 MgrID values")]
    public void Suggestion_Accept_MakesTheEditInOneStep(string sentence)
    {
        var cut = Checked(Id, Link, Thing);
        var before = Model(cut).Text;

        cut.On($"#overview-suggestions [aria-label^='Accept: {sentence}']", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotEqual(before, Model(cut).Text));
        cut.On("#undo", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(before, Model(cut).Text));
        Assert.False(Model(cut).CanUndo);
    }

    [Fact]
    public void Suggestion_AcceptAThing_ConfirmsItWhereItWasDrawnWithItsCount()
    {
        var cut = Checked(Id, Link, Thing);
        var circle = cut.Find(".node.suggested").GetAttribute("style")!;

        cut.On("[aria-label^='Accept: Designation has 6 values']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("6 values", cut.Find("[data-node='Designation']").TextContent, StringComparison.Ordinal));
        var document = Model(cut).Document!;
        Assert.True(document.Classes["Designation"].IsConfirmed);
        Assert.False(document.Classes["Employee"].IsConfirmed);
        Assert.Contains(OntologyMapLinks(document), link => link is { Target: "Designation", Confirmed: true });
        Assert.StartsWith(circle[..circle.IndexOf(";width", StringComparison.Ordinal)], cut.Find("[data-node='Designation']").GetAttribute("style"), StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".node.suggested"));
    }

    [Fact]
    public void Suggestion_AcceptLinkThatNeedsAnId_SetsBoth()
    {
        var cut = Checked(Id, Link, Thing);

        cut.On("[aria-label^='Accept: 59 of 59 MgrID']", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotEmpty(OntologyMapLinks(Model(cut).Document!)));
        var document = Model(cut).Document!;
        Assert.True(document.SlotOf("Employee", "EmpID")!.Identifier);
        var link = Assert.Single(OntologyMapLinks(document));
        Assert.Equal(("Employee", true, 1d), (link.Target, link.Confirmed, link.Match));
        // The ID is settled with it, so only the thing is left to suggest.
        Assert.Single(cut.FindAll(".proposal.under, .proposal .chip"));
    }

    [Fact]
    public void Suggestion_AcceptAll_IsOneStep()
    {
        var cut = Checked(Id, Link, Thing);

        cut.On("#overview-accept-all", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["Employee", "Designation"], Model(cut).Document!.Classes.Keys));
        Assert.Equal(2, OntologyMapLinks(Model(cut).Document!).Count);
        Assert.Empty(cut.FindAll("#overview-suggestions"));
        cut.On("#undo", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("#overview-suggestions li").Count));
    }

    [Fact]
    public void Suggestion_Dismiss_IsRememberedInTheLayout()
    {
        var cut = Checked(Id, Link, Thing);

        cut.On("#overview-suggestions [aria-label^='Dismiss: Designation']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#overview-suggestions li").Count));
        Assert.Empty(cut.FindAll(".node.suggested"));
        Assert.False(Model(cut).IsDirty);
        // Saving the picture draws nothing, and bUnit looks again only when something is drawn.
        Assert.True(SpinWait.SpinUntil(() => Api.SavedLayouts.Count > 0, TimeSpan.FromSeconds(10)));
        Assert.EndsWith(".DESIGNATION:", Assert.Single(Api.SavedLayouts[^1].Dismissed), StringComparison.Ordinal);
        cut.On("#overview-check", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#overview-suggestions li").Count));
    }

    [Fact]
    public void Suggestion_WhatItNamesChanged_Goes()
    {
        var cut = Checked(Id, Link, Thing);
        Assert.Equal(3, cut.FindAll("#overview-suggestions li").Count);

        cut.On(_ =>
        {
            Model(cut).Apply(document => Client.Ontologies.OntologyMapEdits.MarkConfidential(document, "Employee", "Designation"), "Mark");
            cut.FindComponent<Client.Ontologies.OntologyPanel>().Instance.Changed.InvokeAsync(null);
        });

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#overview-suggestions li").Count));
    }

    [Fact]
    public void Overview_TooFewRows_SaysSo()
    {
        Api.SampleReport = new OntologySampleReport([], []) { TooFewRows = ["Employee"] };
        var cut = Open(OntologySamples.FreshHr);
        Assert.Empty(cut.FindAll("#overview-too-few"));

        cut.On("#overview-check", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Employee: too few rows to tell more (20 needed).", cut.Find("#overview-too-few").TextContent));
    }

    [Fact]
    public void Ask_ShowsWhatChatWouldDo_AndSelectingShowsTheThing()
    {
        var cut = Open(OntologySamples.HrYaml);

        cut.On("#map-question", each => each.Input("who reports to Priya Shah?"));

        cut.WaitForAssertion(() => Assert.Equal("Chat would use Employee.", cut.Find("#question-preview").TextContent));
        Assert.Contains("Each Employee reports to one Employee, the Manager.", cut.Find("#question-links").TextContent, StringComparison.Ordinal);
        Assert.Contains("SELECT EmpID, FirstName", cut.Find("#question-reads").TextContent, StringComparison.Ordinal);
        Assert.Contains("Employee.salary", cut.Find("#question-masked").TextContent, StringComparison.Ordinal);
        Assert.Equal("Designation.", cut.Find("#question-unused").TextContent);
        Assert.Equal("Nothing has run.", cut.Find("#question-nothing-ran").TextContent);

        cut.On("[data-node='Designation']", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("Designation", cut.Find("#panel-title").TextContent));
        Assert.NotEmpty(cut.FindAll(".node.quiet"));
    }

    [Fact]
    public void Ask_NothingNamed_SaysChatLooksAtEverything()
    {
        var cut = Open(OntologySamples.HrYaml);

        cut.On("#map-question", each => each.Input("what is the weather"));

        cut.WaitForAssertion(() => Assert.Equal(
            "The question names nothing on this map, so Chat would look at everything confirmed: Employee, Designation.", cut.Find("#question-preview").TextContent));
        Assert.Empty(cut.FindAll(".node.quiet"));
    }

    [Fact]
    public void Ask_DraftNamed_OffersConfirm()
    {
        var cut = Open(OntologySamples.HrYaml.Replace("neurail.values_of: Designation, neurail.status: confirmed", "neurail.values_of: Designation, neurail.status: draft", StringComparison.Ordinal));
        Assert.False(Model(cut).Document!.Classes["Designation"].IsConfirmed);
        cut.On("#map-question", each => each.Input("which designation has the employee"));
        cut.WaitForAssertion(() => Assert.Contains("Designation", cut.Find("#question-drafts").TextContent, StringComparison.Ordinal));
        Assert.Contains("quiet", cut.Find("[data-node='Designation']").ClassList);

        cut.On("#question-drafts [aria-label='Confirm Designation']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Chat would use Employee, Designation.", cut.Find("#question-preview").TextContent));
        Assert.Empty(cut.FindAll("#question-drafts"));
    }

    [Fact]
    public void Ask_TextThatDoesntReadForAMoment_StaysOnTheText()
    {
        var cut = Open(OntologySamples.HrYaml);
        cut.On("#map-question", each => each.Input("who reports to Priya Shah?"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#question-details")));
        cut.On(screen => screen.FindAll(".panel .mud-tab")[1].Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#ontology-text")));

        cut.On("#ontology-text", each => each.Input("classes: ["));
        cut.WaitForAssertion(() => Assert.Null(Model(cut).Document));
        cut.On("#ontology-text", each => each.Input(OntologySamples.HrYaml + "\n"));

        cut.WaitForAssertion(() => Assert.NotNull(Model(cut).Document));
        Assert.Contains("mud-tab-active", cut.FindAll(".panel .mud-tab")[1].ClassList);
        Assert.NotEmpty(cut.FindAll(".node.quiet"));
    }

    [Fact]
    public void Ask_TwoThingsThatReadTheSame_BothAreListed()
    {
        const string Body = "slots: [code], annotations: { neurail.source: db, neurail.table: ";
        var cut = Open($"name: x\nclasses:\n  Gamma: {{ {Body}g }} }}\n  Alpha: {{ {Body}t }} }}\n  Beta: {{ {Body}t }} }}\nslots:\n  code: {{}}\n");

        cut.On("#map-question", each => each.Input("alpha and beta"));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#question-reads li").Count));
        cut.On("#map-question", each => each.Input("gamma, alpha and beta"));

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("#question-reads li").Count));
        cut.On("#map-question", each => each.Input("beta and alpha"));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#question-reads li").Count));
    }

    [Fact]
    public async Task Ask_Escape_EndsIt()
    {
        var cut = Open(OntologySamples.HrYaml);
        cut.On("#map-question", each => each.Input("designations"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#question-details")));

        await cut.InvokeAsync(cut.FindComponent<Client.Ontologies.OntologyGraphView>().Instance.EscapePressed);

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#question-details, .node.quiet")));
        Assert.True(string.IsNullOrEmpty(cut.Find("#map-question").GetAttribute("value")));
    }

    [Fact]
    public void Tell_ANewLink_IsDrawnDashedAndAppliedFromTheGraph()
    {
        var cut = Open(OntologySamples.FreshHr);
        cut.On("#map-command", each => each.Input("an employee reports to an employee"));
        cut.On("#map-command", each => each.KeyDown("Enter"));
        cut.WaitForAssertion(() => Assert.Equal("reports to?", cut.Find(".proposal .chip").TextContent));

        cut.On(".proposal .yes", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("reports to", Assert.Single(OntologyMapLinks(Model(cut).Document!)).Title));
        Assert.Empty(cut.FindAll(".proposal, #proposals"));
    }

    [Fact]
    public void Focus_FromThePanel_ShowsTheThingAndItsNeighbours()
    {
        var cut = Open(NeuRail.TestKit.Ontology.BigOntology.Yaml(12, 14));
        cut.On(screen => screen.FindAll("[data-node]")[0].Click());

        cut.On("#panel-focus", each => each.Click());

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".node.quiet")));
        Assert.Equal("true", cut.Find("#panel-focus").GetAttribute("aria-pressed"));
        cut.On("#panel-focus", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".node.quiet")));
    }

    private static IReadOnlyList<Client.Ontologies.MapLink> OntologyMapLinks(OntologyDocument document) => Client.Ontologies.OntologyMapEdits.Links(document);

    private static Client.Ontologies.OntologyEditorModel Model(IRenderedComponent<OntologyPage> cut) => cut.FindComponent<Client.Ontologies.OntologyPanel>().Instance.Model;

    private IRenderedComponent<OntologyPage> Checked(params OntologySuggestion[] suggestions)
    {
        Api.SampleReport = new OntologySampleReport([], []) { Suggestions = suggestions };
        var cut = Open(OntologySamples.FreshHr);
        cut.On("#overview-check", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal(suggestions.Length, cut.FindAll("#overview-suggestions li").Count));
        return cut;
    }

    private IRenderedComponent<OntologyPage> Open(string text)
    {
        var ontology = Api.AddOntology("Hr", text);
        Navigation.NavigateTo($"ontologies/{ontology.Id}");
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "hr-db", CredentialDto.DatabaseKind, new Dictionary<string, string>(), true, true, FakeNeuRailApi.Now));
        Render<MudPopoverProvider>();
        return Render<OntologyPage>(parameters => parameters.Add(page => page.Id, ontology.Id).Add(page => page.LayoutPause, TimeSpan.FromMilliseconds(20)));
    }
}
