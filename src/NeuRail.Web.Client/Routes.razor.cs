using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client;

/// <summary>The router: every page with its layout; signed-out visitors go to the sign-in page.</summary>
public sealed partial class Routes
{
    /// <summary>
    /// The signed-in user's preferences, read by the server while it renders the page. Blazor hands the same value to
    /// the WebAssembly app, so both start in the user's theme (DEC-028).
    /// </summary>
    [Parameter]
    public PreferencesDto? Preferences { get; set; }

    [Inject]
    private UserPreferencesState PreferencesState { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnParametersSet() => PreferencesState.Initialize(Preferences);
}
