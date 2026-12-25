using System.Security.Claims;
using System.Text.Json;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The signed-in user's preferences (DEC-028), kept as JSON on the user row. A missing, unreadable or out-of-range
/// stored document gives the defaults, so a bad value never breaks a page. <c>App.razor</c> reads them to render the
/// page in the user's theme; <c>/api/v1/preferences</c> changes them.
/// </summary>
/// <param name="db">The database.</param>
internal sealed class UserPreferences(NeuRailDbContext db)
{
    /// <summary>Reads a user's preferences.</summary>
    /// <param name="user">The user; the defaults when nobody is signed in.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The preferences.</returns>
    public async Task<PreferencesDto> GetAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        return UserId(user) is { } id ? await GetAsync(id, cancellationToken) : PreferencesDto.Default;
    }

    /// <summary>Reads a user's preferences by the user's id, for work outside a request, such as a run's worker.</summary>
    /// <param name="id">The user's id.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The preferences; the defaults when the account is gone.</returns>
    public async Task<PreferencesDto> GetAsync(string id, CancellationToken cancellationToken)
    {
        var stored = await db.Users.AsNoTracking().Where(row => row.Id == id).Select(row => row.Preferences).FirstOrDefaultAsync(cancellationToken);
        return Read(stored);
    }

    /// <summary>Saves a user's whole preferences document; check it with <see cref="Problems"/> first.</summary>
    /// <param name="user">The signed-in user.</param>
    /// <param name="preferences">The new preferences.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns><see langword="false"/> when the account no longer exists.</returns>
    public async Task<bool> SaveAsync(ClaimsPrincipal user, PreferencesDto preferences, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(preferences, JsonSerializerOptions.Web);
        return UserId(user) is { } id
            && await db.Users.Where(row => row.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Preferences, json), cancellationToken) == 1;
    }

    /// <summary>Checks that every value is one the app offers.</summary>
    /// <param name="preferences">The preferences to check.</param>
    /// <returns>The problems by field (camelCase, as in JSON); empty when there are none.</returns>
    public static Dictionary<string, string[]> Problems(PreferencesDto preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(preferences.Theme))
        {
            errors["theme"] = ["Choose the light or the dark theme."];
        }

        if (!Enum.IsDefined(preferences.ProjectView))
        {
            errors["projectView"] = ["Show projects as tiles or as a list."];
        }

        if (!Enum.IsDefined(preferences.WidgetPanel))
        {
            errors["widgetPanel"] = ["Let the widget panel float or dock it."];
        }

        if (!Enum.IsDefined(preferences.EditorView))
        {
            errors["editorView"] = ["Choose the Designer or the Expert view."];
        }

        return errors;
    }

    /// <summary>Reads a stored preferences document.</summary>
    /// <param name="json">The stored JSON, if any.</param>
    /// <returns>The preferences, or the defaults when the document is missing, unreadable or out of range.</returns>
    internal static PreferencesDto Read(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return PreferencesDto.Default;
        }

        try
        {
            return JsonSerializer.Deserialize<PreferencesDto>(json, JsonSerializerOptions.Web) is { } stored && Problems(stored).Count == 0
                ? stored
                : PreferencesDto.Default;
        }
        catch (JsonException)
        {
            return PreferencesDto.Default;
        }
    }

    private static string? UserId(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier) : null;
}
