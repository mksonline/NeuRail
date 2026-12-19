using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Layout;

/// <summary>
/// The shell (R1.24): a top bar with the navigation button, the light/dark switch and the settings menu (the account,
/// Security, Profile and Sign out, Q17), the left navigation with every section (<see cref="AppSections"/>), and the
/// page. The theme and the MudBlazor hosts come from <see cref="NeuRailProviders"/>.
/// </summary>
public sealed partial class MainLayout : IDisposable
{
    private static IReadOnlyList<AppSection> Sections => AppSections.All;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [Inject]
    private INeuRailApi Api { get; set; } = default!;

    private bool NavigationOpen { get; set; } = true;

    private bool IsDark => Preferences.Current.Theme == ThemeMode.Dark;

    /// <summary>Stops following preference changes.</summary>
    public void Dispose() => Preferences.Changed -= OnPreferencesChanged;

    /// <inheritdoc />
    protected override void OnInitialized() => Preferences.Changed += OnPreferencesChanged;

    private void OnPreferencesChanged() => _ = InvokeAsync(StateHasChanged);

    private void ToggleNavigation() => NavigationOpen = !NavigationOpen;

    // Sign out is a menu item like the others, so the keyboard reaches it; the server ends the session, then the
    // sign-in page loads in full, so nothing of this session stays in the app.
    private async Task SignOutAsync()
    {
        try
        {
            await Api.SignOutAsync(CancellationToken.None);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            // The session had ended already; the sign-in page is where the user is going anyway.
        }
        catch (ApiException exception)
        {
            Snackbar.Add($"You're still signed in: {exception.Message}", Severity.Warning);
            return;
        }

        Navigation.NavigateTo("account/login", forceLoad: true);
    }

    // The theme changes at once; a failed save only means the next page load starts in the old theme.
    private async Task ToggleThemeAsync()
    {
        try
        {
            await Preferences.SaveAsync(new PreferencesChangeDto(Theme: IsDark ? ThemeMode.Light : ThemeMode.Dark), CancellationToken.None);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Snackbar.Add($"The theme changed, but it wasn't saved: {exception.Message}", Severity.Warning);
        }
    }
}
