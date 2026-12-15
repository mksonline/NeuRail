using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Layout;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Layout;

/// <summary>The project page's full-window layout (Q10): the page and the shared theme, with no navigation or app bar.</summary>
public sealed class EditorLayoutTests : ClientTestContext
{
    [Fact]
    public void Render_Page_FillsTheWindowWithoutNavigation()
    {
        var cut = RenderLayout();

        Assert.Contains("editor body", cut.Find(".editor-layout").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".mud-drawer"));
        Assert.Empty(cut.FindAll(".mud-appbar"));
    }

    [Fact]
    public void Theme_DarkPreference_IsDark()
    {
        Preferences.Initialize(PreferencesDto.Default with { Theme = ThemeMode.Dark });

        var cut = RenderLayout();

        Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
    }

    [Fact]
    public async Task Theme_ChangedElsewhere_FollowsIt()
    {
        var cut = RenderLayout();

        await cut.InvokeAsync(() => Preferences.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), CancellationToken.None));

        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode)));
    }

    [Fact]
    public async Task Dispose_Providers_StopFollowingPreferences()
    {
        var cut = RenderLayout();
        var providers = cut.FindComponent<NeuRailProviders>();
        var renders = providers.RenderCount;

        providers.Instance.Dispose();
        await cut.InvokeAsync(() => Preferences.SaveAsync(new PreferencesChangeDto(Theme: ThemeMode.Dark), CancellationToken.None));

        Assert.Equal(renders, providers.RenderCount);
    }

    private IRenderedComponent<EditorLayout> RenderLayout() =>
        Render<EditorLayout>(parameters => parameters.Add(layout => layout.Body, (RenderFragment)(builder => builder.AddContent(0, "editor body"))));
}
