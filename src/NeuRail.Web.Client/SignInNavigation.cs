using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client;

/// <summary>Sends the browser to the sign-in page, which the server renders (it isn't a WebAssembly page).</summary>
public static class SignInNavigation
{
    /// <summary>The server's sign-in page, relative to the app's base address.</summary>
    public const string LoginPath = "account/login";

    /// <summary>Loads the sign-in page, which brings the user back to the current page after signing in.</summary>
    /// <param name="navigation">The navigation manager.</param>
    public static void NavigateToSignIn(this NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        var returnUrl = new Uri(navigation.Uri).PathAndQuery;
        navigation.NavigateTo($"{LoginPath}?ReturnUrl={Uri.EscapeDataString(returnUrl)}", forceLoad: true);
    }
}
