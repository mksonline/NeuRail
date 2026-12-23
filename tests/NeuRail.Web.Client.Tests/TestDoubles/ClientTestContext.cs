using AngleSharp.Dom;
using Bunit;
using Bunit.TestDoubles;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>
/// A bUnit context set up like the browser: MudBlazor services with loose JavaScript interop, the fake API, a signed-in
/// user and the interactive WebAssembly renderer, so pages load their data as they do after prerendering.
/// </summary>
public abstract class ClientTestContext : BunitContext
{
    /// <summary>The signed-in user's name.</summary>
    public const string UserName = "ada@neurail.test";

    /// <summary>Sets up the context.</summary>
    protected ClientTestContext()
    {
        // Every service is registered before SetRendererInfo, which builds the service provider.
        JSInterop.Mode = JSRuntimeMode.Loose;

        // bUnit waits 1 second by default; under the full check's coverage run the thread pool can be busy for longer, so a
        // wait timed out before its check ever ran (M12.1b). A passing wait still returns as soon as its check passes.
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
        Services.AddMudServices();
        Services.AddSingleton<INeuRailApi>(Api);
        Services.AddSingleton<IEditorApi>(Api);
        Services.AddSingleton<IOntologyApi>(Api);
        Services.AddScoped<Client.Ontologies.OntologyMapLaunch>();
        Services.AddSingleton<Client.Editor.Properties.PropertyEditorRegistry>();
        Services.AddScoped<UserPreferencesState>();
        Services.AddSingleton(LiveCheck);
        Services.AddSingleton<AntiforgeryStateProvider>(new FakeAntiforgery(AntiforgeryToken));
        Authorization = AddAuthorization();
        Authorization.SetAuthorized(UserName);
        SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
    }

    /// <summary>
    /// The editor's live check (R4.12): off in tests unless a test class turns it on, so a page test's calls to the fake API
    /// don't depend on a timer.
    /// </summary>
    protected virtual Client.Editor.LiveCheckSettings LiveCheck => Client.Editor.LiveCheckSettings.Default with { Enabled = false };

    /// <summary>The antiforgery token the server gave the page.</summary>
    public const string AntiforgeryToken = "token-1";

    /// <summary>The fake API the pages call.</summary>
    protected FakeNeuRailApi Api { get; } = new();

    /// <summary>The signed-in state; tests can sign the user out.</summary>
    protected BunitAuthorizationContext Authorization { get; }

    /// <summary>bUnit's navigation manager, which records navigations.</summary>
    protected BunitNavigationManager Navigation => Services.GetRequiredService<BunitNavigationManager>();

    /// <summary>The signed-in user's preferences, as the pages see them.</summary>
    protected UserPreferencesState Preferences => Services.GetRequiredService<UserPreferencesState>();

    /// <summary>The popover host after <see cref="RenderHosts"/>, where open menus render their items.</summary>
    protected IRenderedComponent<MudPopoverProvider> Popovers { get; private set; } = default!;

    /// <summary>The messages the page showed in snackbars, oldest first.</summary>
    protected IReadOnlyList<string> SnackbarMessages =>
        [.. Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message ?? string.Empty)];

    /// <summary>Renders the popover and dialog hosts that the layout provides in the app.</summary>
    /// <returns>The dialog host, where open dialogs render.</returns>
    protected IRenderedComponent<MudDialogProvider> RenderHosts()
    {
        Popovers = Render<MudPopoverProvider>();
        return Render<MudDialogProvider>();
    }

    /// <summary>
    /// Clicks the open menu item with the given text, in the popover host, once the menu has rendered it. It is found and
    /// clicked on the renderer's thread, as <see cref="RenderedComponentExtensions"/> explains.
    /// </summary>
    /// <param name="text">The item's text.</param>
    protected void ClickMenuItem(string text)
    {
        Popovers.WaitForAssertion(() => Assert.Single(Popovers.FindAll(".mud-menu-item"), item => item.TextContent.Trim() == text));
        Popovers.On(screen => screen.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == text).Click());
    }

    // Dialog buttons have no id, so they are found by their text.
    private static void WaitForButton<T>(IRenderedComponent<T> cut, string text)
        where T : IComponent
    {
        ArgumentNullException.ThrowIfNull(cut);
        // A dialog renders after the click that opens it, so wait for the button instead of looking once.
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("button"), button => button.TextContent.Trim() == text));
    }

    /// <summary>
    /// Clicks the button with the given text once it has rendered, on the renderer's thread. What its handler awaits can
    /// still come later; <see cref="ClickButtonAsync"/> waits for that too.
    /// </summary>
    /// <typeparam name="T">The component that rendered the buttons.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="text">The button text.</param>
    protected static void ClickButton<T>(IRenderedComponent<T> cut, string text)
        where T : IComponent
    {
        WaitForButton(cut, text);
        cut.On(screen => screen.FindAll("button").Single(button => button.TextContent.Trim() == text).Click());
    }

    /// <summary>
    /// Clicks the button with the given text once it has rendered, finding and clicking it in one step on the renderer's
    /// dispatcher, and waits for the click's handler.
    /// </summary>
    /// <remarks>
    /// <c>Click()</c> queues the click and drops its errors, so a dialog that renders again between finding the button and
    /// the queued click loses the click without a sign. Here no render can come in between, and a failed click throws.
    /// </remarks>
    /// <typeparam name="T">The component that rendered the buttons.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="text">The button text.</param>
    /// <returns>A task that completes when the click's handler has finished.</returns>
    protected static Task ClickButtonAsync<T>(IRenderedComponent<T> cut, string text)
        where T : IComponent
    {
        WaitForButton(cut, text);
        return cut.InvokeAsync(() => cut.FindAll("button")
            .Single(button => button.TextContent.Trim() == text)
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));
    }

    /// <summary>The text field with the given id: MudBlazor puts the id on the input element.</summary>
    /// <typeparam name="T">The component under test.</typeparam>
    /// <param name="cut">The rendered component.</param>
    /// <param name="id">The id given to the MudBlazor field.</param>
    /// <returns>The input element.</returns>
    protected static IElement Field<T>(IRenderedComponent<T> cut, string id)
        where T : IComponent
    {
        ArgumentNullException.ThrowIfNull(cut);
        return cut.Find($"input#{id}, textarea#{id}, #{id} input");
    }
}
