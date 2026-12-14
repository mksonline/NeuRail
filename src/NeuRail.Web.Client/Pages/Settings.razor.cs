using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The Settings page (R1.30), opened from the settings menu: the theme, whether the editor's widget panel floats or is
/// docked, and the editor's Designer or Expert view. Each choice is saved as soon as it is made (DEC-028).
/// </summary>
public sealed partial class Settings
{
    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    private string? Error { get; set; }

    private PreferencesDto Current => Preferences.Current;

    /// <summary>Stops following preference changes.</summary>
    public void Dispose() => Preferences.Changed -= OnChanged;

    /// <inheritdoc />
    protected override void OnInitialized() => Preferences.Changed += OnChanged;

    private void OnChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task SaveAsync(PreferencesChangeDto change)
    {
        Error = null;
        try
        {
            await Preferences.SaveAsync(change, CancellationToken.None);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Error = $"Your choice applies now, but it couldn't be saved: {exception.Message}";
        }
    }
}
