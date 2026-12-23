using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using VariablesPage = NeuRail.Web.Client.Pages.Variables;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The Variables page (R1.38, Q18): laid out like Projects (tiles or a list, pages of six, search, Add New), with the
/// variable dialog for static and runtime variables and a delete confirmation that names the projects using one.
/// </summary>
public sealed class VariablesTests : ClientTestContext
{
    [Fact]
    public void Render_NoVariables_InvitesToAddOne()
    {
        var cut = RenderVariables();

        Assert.Equal("No variables yet. Press Add New to create one.", cut.Find("#empty").TextContent);
        Assert.Equal("Search variables", cut.Find("#search").GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_StaticVariable_ShowsNameKindTypeValueAndReference()
    {
        var variable = Api.AddVariable("Audience", "World");

        var cut = RenderVariables();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Equal("Audience", tile.QuerySelector(".tile-link")?.TextContent);
        Assert.Equal(["Static", "Text"], tile.QuerySelectorAll(".chip").Select(chip => chip.TextContent));
        Assert.Equal("World", tile.QuerySelector(".value")?.TextContent);
        Assert.Equal("$var:Audience", tile.QuerySelector(".reference")?.TextContent);
        Assert.Contains($"accent-{VariablesPage.AccentOf(variable)}", tile.ClassList);
        Assert.Equal("Edit Audience", tile.QuerySelector($"#edit-{variable.Id}")?.GetAttribute("aria-label"));
    }

    [Fact]
    public void Render_RuntimeVariable_SaysARunSetsIt()
    {
        var variable = Api.AddVariable("Answer");

        var cut = RenderVariables();

        var tile = Assert.Single(cut.FindAll("#tiles .tile"));
        Assert.Equal(["Runtime", "Set by a run"], tile.QuerySelectorAll(".chip").Select(chip => chip.TextContent));
        Assert.Equal("No value until a run sets it", tile.QuerySelector(".value")?.TextContent);
        Assert.NotEqual(VariablesPage.AccentOf(Api.AddVariable("Static", "1")), VariablesPage.AccentOf(variable));
    }

    [Fact]
    public void Render_ListPreference_ShowsARowPerVariable()
    {
        Preferences.Initialize(PreferencesDto.Default with { ProjectView = ListView.List });
        Api.AddVariable("Count", "42");
        Api.AddVariable("Empty", string.Empty);

        var cut = RenderVariables();

        var rows = cut.FindAll("#list tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Number", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("(empty)", rows[1].TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("#tiles"));
    }

    [Fact]
    public void ChangeView_ToList_SavesThePreference()
    {
        Api.AddVariable("Audience", "World");
        var cut = RenderVariables();

        cut.On("#view-list", each => each.Click());

        Assert.NotNull(cut.Find("#list"));
        Assert.Equal(ListView.List, Assert.Single(Api.SavedPreferences).ProjectView);
    }

    [Fact]
    public async Task Search_Text_AsksTheServerFromPageOne()
    {
        Api.AddVariable("Audience", "World");
        Api.AddVariable("Tone", "Cheerful");
        var cut = RenderVariables();

        await cut.InvokeAsync(() => cut.FindComponents<MudTextField<string>>()[0].Instance.ValueChanged.InvokeAsync("cheer"));

        Assert.Equal("GetVariables cheer|1|6", Api.Calls[^1]);
        Assert.Contains("Tone", Assert.Single(cut.FindAll(".variable")).TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Search_NoMatch_SaysSo()
    {
        Api.AddVariable("Audience", "World");
        var cut = RenderVariables();

        cut.On(_ => cut.FindComponents<MudTextField<string>>()[0].Instance.ValueChanged.InvokeAsync("zzz"));

        cut.WaitForAssertion(() => Assert.Equal("No variable matches the search.", cut.Find("#empty").TextContent));
    }

    [Fact]
    public async Task Pages_SevenVariables_ShowsSixThenOne()
    {
        for (var i = 1; i <= 7; i++)
        {
            Api.AddVariable($"V{i}", "x");
        }

        var cut = RenderVariables();
        Assert.Equal(6, cut.FindAll(".variable").Count);
        await cut.InvokeAsync(() => cut.FindComponent<MudPagination>().Instance.SelectedChanged.InvokeAsync(2));

        Assert.Equal("Items 7 to 7 of 7", cut.Find("#range").TextContent);
    }

    [Fact]
    public void Add_StaticVariable_CreatesItWithItsValueAndShowsTheType()
    {
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On("#add", each => each.Click());

        dialogs.On("#variable-name", each => each.Input(" Audience "));
        dialogs.On("#variable-value", each => each.Input("42"));
        Assert.Contains("Type: Number", dialogs.Markup, StringComparison.Ordinal);
        dialogs.On("#variable-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateVariable Audience|Static|42", Api.Calls));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".variable")));
    }

    [Fact]
    public async Task Add_RuntimeVariable_SendsNoValue()
    {
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On("#add", each => each.Click());

        dialogs.On("#variable-name", each => each.Input("Answer"));
        var runtime = dialogs.FindComponents<MudRadio<VariableKind>>()[1];
        await dialogs.InvokeAsync(() => runtime.Find("input").Click());
        Assert.Empty(dialogs.FindAll("#variable-value"));
        Assert.NotNull(dialogs.Find("#variable-runtime-note"));
        dialogs.On("#variable-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("CreateVariable Answer|Runtime|", Api.Calls));
    }

    [Theory]
    [InlineData("1st")]
    [InlineData("has space")]
    public void Add_InvalidName_ShowsTheRuleAndCantSave(string name)
    {
        var dialogs = RenderHosts();
        Render<VariablesPage>().On("#add", each => each.Click());

        dialogs.On("#variable-name", each => each.Input(name));

        Assert.Contains("Start with a letter or _", dialogs.Markup, StringComparison.Ordinal);
        Assert.True(dialogs.Find("#variable-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_ValueWithAReference_ShowsWhyAndCantSave()
    {
        var dialogs = RenderHosts();
        Render<VariablesPage>().On("#add", each => each.Click());

        dialogs.On("#variable-name", each => each.Input("Greeting"));
        dialogs.On("#variable-value", each => each.Input("Hi $var:Audience"));

        Assert.Contains("$var: always starts a reference", dialogs.Markup, StringComparison.Ordinal);
        Assert.True(dialogs.Find("#variable-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Add_NameInUse_ShowsTheServersProblemAndStaysOpen()
    {
        Api.AddVariable("Audience", "World");
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On("#add", each => each.Click());

        dialogs.On("#variable-name", each => each.Input("audience"));
        dialogs.On("#variable-save", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Contains("A variable named \"audience\" already exists.", dialogs.Markup, StringComparison.Ordinal));
        Assert.NotNull(dialogs.Find("#variable-name"));
        Assert.Single(Api.Variables);
    }

    [Fact]
    public void Add_Cancelled_CreatesNothing()
    {
        var dialogs = RenderHosts();
        Render<VariablesPage>().On("#add", each => each.Click());

        dialogs.On("#variable-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#variable-name")));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("CreateVariable", StringComparison.Ordinal));
    }

    [Fact]
    public void Edit_Renamed_WarnsAboutReferencesAndSaves()
    {
        var variable = Api.AddVariable("Audience", "World");
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On($"#edit-{variable.Id}", each => each.Click());

        Assert.Equal("Audience", dialogs.Find("#variable-name").GetAttribute("value"));
        Assert.Empty(dialogs.FindAll("#variable-renamed"));
        dialogs.On("#variable-name", each => each.Input("Reader"));
        Assert.Contains("$var:Audience keep that name", dialogs.Find("#variable-renamed").TextContent, StringComparison.Ordinal);
        dialogs.On("#variable-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Reader", Assert.Single(cut.FindAll(".variable")).TextContent, StringComparison.Ordinal));
        Assert.Contains("UpdateVariable Reader|Static|World", Api.Calls);
    }

    [Fact]
    public void Edit_FromTheName_OpensTheDialog()
    {
        Api.AddVariable("Audience", "World");
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();

        cut.On(".tile-link", each => each.Click());

        Assert.Equal("Audience", dialogs.Find("#variable-name").GetAttribute("value"));
    }

    [Fact]
    public void Delete_UsedByProjects_NamesThemAndDeletesOnConfirm()
    {
        var variable = Api.AddVariable("Audience", "World");
        Api.VariableUsage[variable.Id] = ["Hello World", "Report"];
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On($"#delete-{variable.Id}", each => each.Click());

        Assert.Contains("These projects still use $var:Audience, which will stop working: Hello World, Report.", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Equal("No variables yet. Press Add New to create one.", cut.Find("#empty").TextContent));
        Assert.Contains($"DeleteVariable {variable.Id}", Api.Calls);
    }

    [Fact]
    public void Delete_Unused_SaysSoAndKeepDeletesNothing()
    {
        var variable = Api.AddVariable("Audience", "World");
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();
        cut.On($"#delete-{variable.Id}", each => each.Click());

        Assert.Contains("No saved project uses it.", dialogs.Markup, StringComparison.Ordinal);
        ClickButton(dialogs, "Keep");

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("No saved project uses it.", dialogs.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteVariable", StringComparison.Ordinal));
    }

    [Fact]
    public void Delete_UsageFails_ShowsTheMessageAndAsksNothing()
    {
        var variable = Api.AddVariable("Audience", "World");
        Api.FailWith(nameof(INeuRailApi.GetVariableUsageAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        var dialogs = RenderHosts();
        var cut = Render<VariablesPage>();

        cut.On($"#delete-{variable.Id}", each => each.Click());

        Assert.Equal("NeuRail can't reach the server.", cut.Find("#error").TextContent.Trim());
        Assert.DoesNotContain("Delete variable", dialogs.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderVariables();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    private IRenderedComponent<VariablesPage> RenderVariables()
    {
        Render<MudPopoverProvider>();
        return Render<VariablesPage>();
    }
}
