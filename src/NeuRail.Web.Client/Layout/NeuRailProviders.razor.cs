using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Layout;

/// <summary>
/// What every layout needs once: the theme in the user's light or dark choice (DEC-028), and the hosts MudBlazor
/// renders popovers, dialogs and snackbars into. <see cref="MainLayout"/> and <see cref="EditorLayout"/> both use it.
/// </summary>
public sealed partial class NeuRailProviders : IDisposable
{
    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    private bool IsDark => Preferences.Current.Theme == ThemeMode.Dark;

    /// <summary>Stops following preference changes.</summary>
    public void Dispose() => Preferences.Changed -= OnPreferencesChanged;

    /// <inheritdoc />
    protected override void OnInitialized() => Preferences.Changed += OnPreferencesChanged;

    private void OnPreferencesChanged() => _ = InvokeAsync(StateHasChanged);
}
