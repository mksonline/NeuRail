using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client;

/// <summary>
/// The signed-in user's preferences while the app runs (DEC-028). <see cref="Routes"/> sets them from the page the
/// server rendered, so the first paint already uses the user's theme; the theme switch and the Projects page change
/// them through <see cref="SaveAsync"/>, which shows the change at once and sends only the changed values to the API.
/// </summary>
/// <param name="api">The API that saves the changes.</param>
public sealed class UserPreferencesState(INeuRailApi api)
{
    private bool _initialized;

    /// <summary>Raised after the preferences change, so the components that show them render again.</summary>
    public event Action? Changed;

    /// <summary>The current preferences; the defaults until <see cref="Initialize"/>.</summary>
    public PreferencesDto Current { get; private set; } = PreferencesDto.Default;

    /// <summary>Takes the preferences the server read, once; later calls keep what the user changed since.</summary>
    /// <param name="preferences">The server's preferences, or <see langword="null"/> to keep the defaults.</param>
    public void Initialize(PreferencesDto? preferences)
    {
        if (_initialized || preferences is null)
        {
            return;
        }

        Current = preferences;
        _initialized = true;
    }

    /// <summary>Shows a change at once, then saves it; the server keeps the values the change doesn't name.</summary>
    /// <param name="change">The values to change.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>A task that completes when the change is saved.</returns>
    /// <exception cref="ApiException">The server didn't save it; it stays in this browser until the next load.</exception>
    public async Task SaveAsync(PreferencesChangeDto change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        Current = change.ApplyTo(Current);
        _initialized = true;
        Changed?.Invoke();
        await api.SavePreferencesAsync(change, cancellationToken).ConfigureAwait(false);
    }
}
