using NeuRail.Core.Services;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// The limits the browser checks before it sends something, so the server's configuration is the only place they are
/// set: <c>/api/v1/limits</c>.
/// </summary>
internal static class LimitsEndpoints
{
    /// <summary>Maps the limits endpoint.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapLimitsEndpoints(this RouteGroupBuilder api) => api.MapGet("/limits", Get);

    private static Ok<LimitsDto> Get(NeuRailLimits limits, DocumentParserRegistry parsers) =>
        TypedResults.Ok(new LimitsDto(limits.UploadBytes, parsers.Extensions));
}
