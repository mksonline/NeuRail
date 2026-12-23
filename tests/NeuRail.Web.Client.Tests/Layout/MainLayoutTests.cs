using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Layout;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Layout;

/// <summary>The shell (R1.24): navigation, the light/dark switch and the settings menu with the account and sign-out.</summary>
public sealed class MainLayoutTests : ClientTestContext
{
    [Fact]
    public void Render_Page_ShowsItInsideTheShell()
    {
        var cut = RenderLayout();

        Assert.Contains("page body", cut.Find(".mud-main-content").TextContent, StringComparison.Ordinal);
        Assert.Equal(
            ["projects", "executions", "assistants", "marketplace", "tools", "credentials", "variables", "api-keys", "document-stores", "ontologies"],
            cut.FindAll(".mud-nav-link").Select(link => link.GetAttribute("href")));
        Assert.Equal("Main", cut.Find("nav.mud-navmenu").GetAttribute("aria-label"));
        Assert.Single(cut.FindAll("nav"));
    }

    [Fact]
    public void SettingsMenu_Opened_ShowsTheUserThenSecurityProfileSettingsStorageEnvironmentAndSignOut()
    {
        var cut = RenderLayout();

        cut.On("button[aria-label=Settings]", each => each.Click());

        Assert.Equal($"Signed in as {UserName}", cut.Find("#account").TextContent);
        Assert.Equal(["Security", "Profile", "Settings", "Storage", "Environment", "Sign out"], cut.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()));
        Assert.Equal("settings/security", cut.Find("#menu-security").GetAttribute("href"));
        Assert.Equal("settings/profile", cut.Find("#menu-profile").GetAttribute("href"));
        Assert.Equal("settings", cut.Find("#menu-settings").GetAttribute("href"));
        Assert.Equal("settings/storage", cut.Find("#menu-storage").GetAttribute("href"));
    }

    [Fact]
    public void SignOut_Chosen_EndsTheSessionAndLoadsTheSignInPage()
    {
        var cut = RenderLayout();
        cut.On("button[aria-label=Settings]", each => each.Click());

        cut.On("#sign-out", each => each.Click());

        cut.WaitForAssertion(() => Assert.EndsWith("account/login", Navigation.Uri, StringComparison.Ordinal));
        Assert.Contains("SignOut", Api.Calls);
        Assert.True(Navigation.History.First().Options.ForceLoad);
    }

    [Fact]
    public void SignOut_SessionAlreadyOver_LoadsTheSignInPage()
    {
        Api.FailWith(nameof(INeuRailApi.SignOutAsync), new ApiException("Unauthorized", ApiException.Unauthorized));
        var cut = RenderLayout();
        cut.On("button[aria-label=Settings]", each => each.Click());

        cut.On("#sign-out", each => each.Click());

        cut.WaitForAssertion(() => Assert.EndsWith("account/login", Navigation.Uri, StringComparison.Ordinal));
    }

    [Fact]
    public void SignOut_ServerUnreachable_SaysYouAreStillSignedIn()
    {
        Api.FailWith(nameof(INeuRailApi.SignOutAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        var cut = RenderLayout();
        cut.On("button[aria-label=Settings]", each => each.Click());

        cut.On("#sign-out", each => each.Click());

        // MudMenuItem closes its menu before it calls OnClick, so the handler can finish after Click returns (Iteration 4 close).
        cut.WaitForAssertion(() => Assert.Equal("You're still signed in: NeuRail can't reach the server.", Assert.Single(Services.GetRequiredService<ISnackbar>().ShownSnackbars).Message));
        Assert.Empty(Navigation.History);
    }

    [Fact]
    public void Render_SignedOut_HasNoThemeSwitchOrSettings()
    {
        Authorization.SetNotAuthorized();

        var cut = RenderLayout();

        Assert.Empty(cut.FindAll("#theme"));
        Assert.Empty(cut.FindAll("button[aria-label=Settings]"));
        Assert.DoesNotContain(UserName, cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Theme_Default_IsLight()
    {
        var cut = RenderLayout();

        Assert.False(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        Assert.Equal("Switch to the dark theme", cut.Find("#theme").GetAttribute("aria-label"));
    }

    [Fact]
    public void Theme_DarkPreference_StartsDark()
    {
        Preferences.Initialize(PreferencesDto.Default with { Theme = ThemeMode.Dark });

        var cut = RenderLayout();

        Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        Assert.Equal("Switch to the light theme", cut.Find("#theme").GetAttribute("aria-label"));
    }

    [Fact]
    public void Theme_Switched_GoesDarkAndSavesIt()
    {
        var cut = RenderLayout();

        cut.On("#theme", each => each.Click());

        Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        Assert.Equal(ThemeMode.Dark, Assert.Single(Api.SavedPreferences).Theme);
    }

    [Fact]
    public void Theme_SwitchedBack_GoesLightAgain()
    {
        Preferences.Initialize(PreferencesDto.Default with { Theme = ThemeMode.Dark });
        var cut = RenderLayout();

        cut.On("#theme", each => each.Click());

        Assert.False(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        Assert.Equal(ThemeMode.Light, Assert.Single(Api.SavedPreferences).Theme);
    }

    [Fact]
    public void Theme_SaveFails_KeepsTheNewThemeAndWarns()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("NeuRail can't reach the server.", ApiException.Unreachable));
        var cut = RenderLayout();

        cut.On("#theme", each => each.Click());

        Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        var snackbar = Assert.Single(Services.GetRequiredService<ISnackbar>().ShownSnackbars);
        Assert.Equal("The theme changed, but it wasn't saved: NeuRail can't reach the server.", snackbar.Message);
    }

    [Fact]
    public void Theme_SessionExpired_LoadsTheSignInPage()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("Unauthorized", ApiException.Unauthorized));
        var cut = RenderLayout();

        cut.On("#theme", each => each.Click());

        Assert.Contains("account/login?ReturnUrl=", Navigation.History.First().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preferences_ChangedElsewhere_RenderTheNewTheme()
    {
        var cut = RenderLayout();

        await cut.InvokeAsync(() => Preferences.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), CancellationToken.None));

        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode)));
    }

    [Fact]
    public void Navigation_Toggled_HidesTheDrawerAndShowsItAgain()
    {
        var cut = RenderLayout();

        cut.On("#menu", each => each.Click());
        Assert.Equal(("false", "Show the navigation"), (cut.Find("#menu").GetAttribute("aria-expanded"), cut.Find("#menu").GetAttribute("aria-label")));
        Assert.False(cut.FindComponent<MudDrawer>().Instance.GetState(x => x.Open));

        cut.On("#menu", each => each.Click());
        Assert.True(cut.FindComponent<MudDrawer>().Instance.GetState(x => x.Open));
    }

    [Fact]
    public async Task Dispose_Layout_StopsFollowingPreferences()
    {
        var cut = RenderLayout();

        cut.Instance.Dispose();
        await cut.InvokeAsync(() => Preferences.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), CancellationToken.None));

        // The layout no longer renders on its own, so its theme switch still offers the dark theme.
        Assert.Equal("Switch to the dark theme", cut.Find("#theme").GetAttribute("aria-label"));
    }

    [Fact]
    public void Theme_UsesNeuRailsColoursInBothPalettesAndTheSystemFonts()
    {
        Assert.Equal("#5B3FD1", NeuRailTheme.Theme.PaletteLight.Primary.ToString(MudBlazor.Utilities.MudColorOutputFormats.Hex).ToUpperInvariant());
        Assert.Equal("#9D8CF2", NeuRailTheme.Theme.PaletteDark.Primary.ToString(MudBlazor.Utilities.MudColorOutputFormats.Hex).ToUpperInvariant());
        Assert.Equal("system-ui", NeuRailTheme.Theme.Typography.Default.FontFamily![0]);
    }

    public static TheoryData<string> Palettes => ["light", "dark"];

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Theme_TextOnItsColours_KeepsTheContrastMinimums(string name)
    {
        Palette palette = name == "light" ? NeuRailTheme.Theme.PaletteLight : NeuRailTheme.Theme.PaletteDark;

        // Labels on filled primary buttons are text (4.5:1); the secondary colour carries only the Check button's icon
        // (3:1); the error red is the Delete project label on menus and dialogs (4.5:1).
        Assert.InRange(Contrast(palette.Primary, palette.PrimaryContrastText), 4.5, 21);
        Assert.InRange(Contrast(palette.Secondary, palette.SecondaryContrastText), 3, 21);
        Assert.InRange(Contrast(palette.Error, palette.Surface), 4.5, 21);
    }

    private static double Contrast(MudBlazor.Utilities.MudColor first, MudBlazor.Utilities.MudColor second)
    {
        static double Channel(byte value)
        {
            var share = value / 255.0;
            return share <= 0.03928 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
        }

        static double Luminance(MudBlazor.Utilities.MudColor color) =>
            (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private IRenderedComponent<MainLayout> RenderLayout() =>
        Render<MainLayout>(parameters => parameters.Add(layout => layout.Body, (RenderFragment)(builder => builder.AddContent(0, "page body"))));
}
