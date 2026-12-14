using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The Settings page (R1.30): the theme, the widget panel mode and the editor view, each saved at once.</summary>
public sealed class SettingsTests : ClientTestContext
{
    [Fact]
    public void Render_ShowsTheCurrentChoices()
    {
        Preferences.Initialize(new PreferencesDto(ThemeMode.Dark, ListView.List, WidgetPanelMode.Docked, EditorView.Expert));

        var cut = Render<Settings>();

        Assert.Equal("Settings", cut.Find("#title").TextContent);
        Assert.Equal(
            ["Dark theme", "Docked: stays at the left of the canvas", "Expert: every setting, ready to change"],
            cut.FindAll(".mud-radio input:checked").Select(input => input.ParentElement!.ParentElement!.TextContent.Trim()));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void Choose_SavesThatChoiceOnly(int group, int option)
    {
        var cut = Render<Settings>();

        cut.FindAll(".mud-radio-group")[group].QuerySelectorAll("input")[option].Click();

        var change = Assert.Single(Api.SavedPreferences);
        Assert.Equal(
            group switch
            {
                0 => new PreferencesChangeDto(Theme: ThemeMode.Dark),
                1 => new PreferencesChangeDto(WidgetPanel: WidgetPanelMode.Docked),
                _ => new PreferencesChangeDto(EditorView: EditorView.Expert),
            },
            change);
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".mud-radio input:checked").Count));
    }

    [Fact]
    public void Choose_NotSaved_SaysSo()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("The server answered 500.", 500));
        var cut = Render<Settings>();

        cut.FindAll(".mud-radio-group")[0].QuerySelectorAll("input")[1].Click();

        Assert.Equal("Your choice applies now, but it couldn't be saved: The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public void Choose_SessionExpired_GoesToSignIn()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("Sign in.", ApiException.Unauthorized));
        var cut = Render<Settings>();

        cut.FindAll(".mud-radio-group")[1].QuerySelectorAll("input")[1].Click();

        Assert.Contains("account/login", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void PreferencesChangeDto_AppliesOnlyWhatItNames()
    {
        var before = new PreferencesDto(ThemeMode.Dark, ListView.List, WidgetPanelMode.Docked, EditorView.Expert);

        Assert.Equal(before with { EditorView = EditorView.Designer }, new PreferencesChangeDto(EditorView: EditorView.Designer).ApplyTo(before));
        Assert.Equal(before with { WidgetPanel = WidgetPanelMode.Floating }, new PreferencesChangeDto(WidgetPanel: WidgetPanelMode.Floating).ApplyTo(before));
        Assert.Equal(new PreferencesDto(ThemeMode.Light, ListView.Tiles, WidgetPanelMode.Floating, EditorView.Designer), PreferencesDto.Default);
    }
}
