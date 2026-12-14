using System.Security.Claims;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>The signed-in user's preferences: <c>/api/v1/preferences</c> (DEC-028).</summary>
internal static class PreferencesEndpoints
{
    /// <summary>Maps the preferences endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapPreferencesEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/preferences", GetAsync);
        api.MapPut("/preferences", SaveAsync);
    }

    private static async Task<Ok<PreferencesDto>> GetAsync(ClaimsPrincipal user, UserPreferences preferences, CancellationToken cancellationToken) =>
        TypedResults.Ok(await preferences.GetAsync(user, cancellationToken));

    // Only the values the change names are replaced, so a tab or device with an older copy can't undo other changes.
    private static async Task<Results<ValidationProblem, NotFound, Ok<PreferencesDto>>> SaveAsync(
        PreferencesChangeDto change, ClaimsPrincipal user, UserPreferences preferences, CancellationToken cancellationToken)
    {
        var merged = change.ApplyTo(await preferences.GetAsync(user, cancellationToken));
        if (UserPreferences.Problems(merged) is { Count: > 0 } errors)
        {
            return TypedResults.ValidationProblem(errors, title: "The preferences have problems.");
        }

        return await preferences.SaveAsync(user, merged, cancellationToken) ? TypedResults.Ok(merged) : TypedResults.NotFound();
    }
}
