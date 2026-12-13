using Bunit;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Pages;
using Flowchemy.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Extensions;

namespace Flowchemy.Web.Client.Tests;

/// <summary>The router: pages for signed-in users, the sign-in page for everyone else, and the not-found page.</summary>
public sealed class RoutesTests : ClientTestContext
{
    [Fact]
    public void Root_SignedIn_ShowsTheProjectsInTheShellAsTheCurrentSection()
    {
        var cut = Render<Routes>();

        cut.WaitForAssertion(() => Assert.Contains("No projects yet.", cut.Markup, StringComparison.Ordinal));
        Assert.EndsWith("/projects", Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal("page", cut.Find(".mud-nav-link[href=projects]").GetAttribute("aria-current"));
    }

    [Fact]
    public void Preferences_FromTheServer_StartTheAppInThatTheme()
    {
        var cut = Render<Routes>(parameters => parameters.Add(routes => routes.Preferences, PreferencesDto.Default with { Theme = ThemeMode.Dark }));

        Assert.True(cut.FindComponent<MudThemeProvider>().Instance.GetState(x => x.IsDarkMode));
        Assert.Equal(ThemeMode.Dark, Preferences.Current.Theme);
    }

    [Theory]
    [InlineData("credentials", "%2Fcredentials")]
    [InlineData("tools", "%2Ftools")]
    [InlineData("projects/5f0c6d3e-2b1a-4c8d-9e7f-1a2b3c4d5e6f", "%2Fprojects%2F5f0c6d3e-2b1a-4c8d-9e7f-1a2b3c4d5e6f")]
    public void Page_SignedOut_LoadsTheSignInPageWithTheWayBack(string address, string returnUrl)
    {
        Authorization.SetNotAuthorized();
        Navigation.NavigateTo(address);

        Render<Routes>();

        var navigation = Navigation.History.First();
        Assert.EndsWith($"account/login?ReturnUrl={returnUrl}", navigation.Uri, StringComparison.Ordinal);
        Assert.True(navigation.Options.ForceLoad);
    }

    [Fact]
    public void Pages_All_NeedASignedInUserExceptNotFound()
    {
        var pages = typeof(Routes).Assembly.GetTypes().Where(type => type.IsDefined(typeof(RouteAttribute), inherit: false)).ToList();

        Assert.Contains(typeof(Executions), pages);
        Assert.Contains(typeof(Marketplace), pages);
        Assert.All(
            pages.Where(page => page != typeof(NotFound)),
            page => Assert.True(page.IsDefined(typeof(AuthorizeAttribute), inherit: true), $"{page.Name} has no [Authorize]."));
        Assert.True(typeof(NotFound).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));
    }

    [Fact]
    public void ProjectAddress_ShowsTheEditorWithoutTheNavigation()
    {
        var project = Api.AddProject("Hello World");
        Navigation.NavigateTo($"projects/{project.Id}");

        var cut = Render<Routes>();

        Assert.NotNull(cut.Find(".editor-layout h1#name"));
        Assert.Empty(cut.FindAll(".mud-nav-link"));
    }

    [Fact]
    public void Section_ShowsItsPageInTheShell()
    {
        Navigation.NavigateTo("executions");

        var cut = Render<Routes>();

        cut.WaitForAssertion(() => Assert.Equal("Executions", cut.Find("h1").TextContent));
        Assert.NotEmpty(cut.FindAll(".mud-nav-link"));
    }

    [Fact]
    public void Section_ToAnotherOne_ShowsTheNewSectionAsCurrent()
    {
        Navigation.NavigateTo("executions");
        var cut = Render<Routes>();

        Navigation.NavigateTo("marketplace");

        cut.WaitForAssertion(() => Assert.Equal("Marketplace", cut.Find("h1").TextContent));
        Assert.Equal("page", cut.Find(".mud-nav-link[href=marketplace]").GetAttribute("aria-current"));
        Assert.Null(cut.Find(".mud-nav-link[href=executions]").GetAttribute("aria-current"));
    }

    [Fact]
    public void UnknownAddress_ShowsTheNotFoundPage()
    {
        Navigation.NavigateTo("no-such-page");

        var cut = Render<Routes>();

        Assert.Contains("There's nothing at this address.", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigateToSignIn_NoNavigationManager_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => SignInNavigation.NavigateToSignIn(null!));
    }
}
