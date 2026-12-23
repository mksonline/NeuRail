using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;
using OntologiesPage = NeuRail.Web.Client.Pages.Ontologies;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Ontologies page (M11.2b): laid out like Variables, with tiles that count things and drafts, Add New (blank or
/// imported) that opens the editor, and a delete that names the workflows still using an ontology instead of deleting.
/// </summary>
public sealed class OntologiesTests : ClientTestContext
{
    private const string Drafted = """
        id: https://neurail.local/onto/Sales
        name: Sales
        classes:
          Customer:
            annotations:
              neurail.status: draft
          Invoice: {}

        """;

    [Fact]
    public void Render_NoOntologies_InvitesToAddOne()
    {
        Render<MudPopoverProvider>();

        var cut = Render<OntologiesPage>();

        Assert.Equal("No ontologies yet. Press Add New to describe a database or file, or import one.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Render_OntologyWithADraft_CountsThingsAndDraftsAndShowsTheReference()
    {
        var ontology = Api.AddOntology("Sales", Drafted);
        Render<MudPopoverProvider>();

        var cut = Render<OntologiesPage>();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Equal(["2 things", "1 draft to confirm"], tile.QuerySelectorAll(".chip").Select(chip => chip.TextContent));
        Assert.Equal("$onto:Sales", tile.QuerySelector(".reference")?.TextContent);
        Assert.Contains("accent-2", tile.ClassList);
        Assert.EndsWith($"ontologies/{ontology.Id}", tile.QuerySelector(".tile-link")?.GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ConfirmedOntology_HasNoDraftChip()
    {
        Api.AddOntology("Billing", OntologySamples.Billing);
        Render<MudPopoverProvider>();

        var tile = Assert.Single(Render<OntologiesPage>().FindAll("#tiles .tile"));

        Assert.Equal(["2 things"], tile.QuerySelectorAll(".chip").Select(chip => chip.TextContent));
        Assert.Contains("accent-1", tile.ClassList);
    }

    [Fact]
    public void Add_Blank_CreatesItAndOpensTheEditor()
    {
        var dialogs = RenderHosts();
        var cut = Render<OntologiesPage>();
        cut.On("#add button", each => each.Click());
        Popovers.WaitForElement("#add-blank");
        Popovers.On("#add-blank", each => each.Click());

        dialogs.WaitForElement("#ontology-name");
        dialogs.On("#ontology-name", each => each.Input(" Sales "));
        dialogs.On("#ontology-create", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateOntology Sales", Api.Calls));
        var created = Assert.Single(Api.OntologyList);
        cut.WaitForAssertion(() => Assert.EndsWith($"ontologies/{created.Id}", Navigation.Uri, StringComparison.Ordinal));
    }

    [Fact]
    public void Add_InvalidName_CantCreate()
    {
        var dialogs = RenderHosts();
        var cut = Render<OntologiesPage>();
        cut.On("#add button", each => each.Click());
        Popovers.WaitForElement("#add-blank");
        Popovers.On("#add-blank", each => each.Click());

        dialogs.WaitForElement("#ontology-name");
        dialogs.On("#ontology-name", each => each.Input("two words"));

        Assert.True(dialogs.Find("#ontology-create").HasAttribute("disabled"));
    }

    [Fact]
    public void Delete_UsedByWorkflows_NamesThemAndDeletesNothing()
    {
        var ontology = Api.AddOntology("Sales", Drafted);
        Api.OntologyUsage[ontology.Id] = ["Reports · Monthly"];
        var dialogs = RenderHosts();
        var cut = Render<OntologiesPage>();

        cut.On($"#delete-{ontology.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("can't be deleted while these workflows use it: Reports · Monthly.", dialogs.Markup, StringComparison.Ordinal));
        ClickButton(dialogs, "OK");
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteOntology", StringComparison.Ordinal));
    }

    [Fact]
    public void Delete_Unused_DeletesOnConfirm()
    {
        var ontology = Api.AddOntology("Sales", Drafted);
        var dialogs = RenderHosts();
        var cut = Render<OntologiesPage>();
        cut.On($"#delete-{ontology.Id}", each => each.Click());

        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Contains($"DeleteOntology {ontology.Id}", Api.Calls));
        cut.WaitForAssertion(() => Assert.Equal("No ontologies yet. Press Add New to describe a database or file, or import one.", cut.Find("#empty").TextContent));
    }

    [Fact]
    public async Task Search_Typed_AsksTheServer()
    {
        Api.AddOntology("Sales", Drafted);
        Render<MudPopoverProvider>();
        var cut = Render<OntologiesPage>();
        var search = cut.FindComponents<MudTextField<string>>().First(field => field.Instance.Placeholder == "Search name or description");

        await cut.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("bill"));

        cut.WaitForAssertion(() => Assert.Contains($"GetOntologies bill|1|{OntologiesPage.PageSize}", Api.Calls));
        cut.WaitForAssertion(() => Assert.Equal("No ontology matches the search.", cut.Find("#empty").TextContent));
    }

    [Fact]
    public void Load_ServerUnreachable_ShowsTheMessage()
    {
        Api.FailWith(nameof(IOntologyApi.GetOntologiesAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        Render<MudPopoverProvider>();

        var cut = Render<OntologiesPage>();

        Assert.Contains("NeuRail can't reach the server.", cut.Markup, StringComparison.Ordinal);
    }
}
