using Bunit;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The Marketplace (R1.42, demo step 18): starters and own templates, search, categories, Use and Delete.</summary>
public sealed class MarketplaceTests : ClientTestContext
{
    private static readonly TemplateDto Starter = new("hello-world", "Hello World", "Say hello.", "Starters", true, [], null);

    [Fact]
    public void Render_Templates_ShowsStartersWithoutDeleteAndOwnWithDelete()
    {
        Api.Templates.Add(Starter);
        Api.Templates.Add(new TemplateDto(Guid.NewGuid().ToString(), "Mine", null, "Docs", false, [], FakeNeuRailApi.Now));

        var cut = RenderPage();

        var tiles = cut.FindAll("#tiles .tile");
        Assert.Equal(2, tiles.Count);
        Assert.Contains("Starter", tiles[0].TextContent, StringComparison.Ordinal);
        Assert.Empty(tiles[0].QuerySelectorAll("[id^=delete-]"));
        Assert.Single(tiles[1].QuerySelectorAll("[id^=delete-]"));
        Assert.Equal(["Docs", "Starters"], cut.FindAll("#categories .mud-chip").Select(chip => chip.TextContent.Trim()));
        Assert.Empty(cut.FindAll("button#add"));
    }

    [Fact]
    public void Render_NoTemplatesInTheCategory_SaysSo()
    {
        var cut = RenderPage();

        Assert.Equal("No templates match the category.", cut.Find("#empty").TextContent);
    }

    [Fact]
    public void Use_Template_CreatesTheProjectAndOpensIt()
    {
        Api.Templates.Add(Starter);
        var cut = RenderPage();

        cut.On("#use-hello-world", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("UseTemplate hello-world", Api.Calls));
        var project = Assert.Single(Api.Projects);
        Assert.EndsWith($"projects/{project.Id}", Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal(["Created \"Hello World\"."], SnackbarMessages);
    }

    [Fact]
    public void Use_TemplateWithSettingsToFillIn_SaysToPressCheck()
    {
        Api.Templates.Add(Starter);
        Api.ImportIssues.Add(ValidationIssue.Error(IssueCodes.InvalidFieldValue, "Choose a file.", null));
        var cut = RenderPage();

        cut.On("#use-hello-world", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["Created \"Hello World\". Press Check to see the setting to fill in."], SnackbarMessages));
    }

    [Fact]
    public void Delete_Confirmed_DeletesTheOwnTemplate()
    {
        var id = Guid.NewGuid();
        Api.Templates.Add(new TemplateDto(id.ToString(), "Mine", null, null, false, [], FakeNeuRailApi.Now));
        var dialogs = RenderHosts();
        var cut = Render<Marketplace>();
        cut.On($"#delete-{id}", each => each.Click());

        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.Contains($"DeleteTemplate {id}", Api.Calls));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#tiles .tile")));
    }

    [Fact]
    public void PageOf_CategoryAndPage_CutsTheMatches()
    {
        var templates = Enumerable.Range(1, 8)
            .Select(i => new TemplateDto(i.ToString(System.Globalization.CultureInfo.InvariantCulture), $"T{i}", null, i % 2 == 0 ? "Even" : "odd", false, [], null))
            .ToList();

        var even = Marketplace.PageOf(templates, "even", 1);
        var past = Marketplace.PageOf(templates, null, 9);

        Assert.Equal((4, 4, 1), (even.Items.Count, even.Total, even.Page));
        Assert.Equal(["Even", "odd"], even.Categories);
        Assert.Equal((2, 8, 2), (past.Items.Count, past.Total, past.Page));
    }

    [Fact]
    public void AccentOf_StarterOrOwnTemplate_IsInRange()
    {
        Assert.InRange(Marketplace.AccentOf(Starter), 0, 7);
        Assert.InRange(Marketplace.AccentOf(Starter with { Id = Guid.NewGuid().ToString() }), 0, 7);
        Assert.Throws<ArgumentNullException>(() => Marketplace.AccentOf(null!));
    }

    private IRenderedComponent<Marketplace> RenderPage()
    {
        Render<MudPopoverProvider>();
        return Render<Marketplace>();
    }
}
