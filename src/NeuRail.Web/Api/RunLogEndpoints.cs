using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The run log (R8.12 to R8.14): <c>GET /api/v1/runs/{runId}/events?after=N</c> streams a run's events from a position
/// as server-sent events, each with its position as the event's id, so a reader that lost its connection, or a page
/// that was reloaded, goes on where it left off. A run that waits or runs is followed only by the person who started
/// it (404 for anyone else), from at most <see cref="RunFeed.MaxReaders"/> places at once (429 above); a run that is over
/// replays from its record for its workspace.
/// <c>GET /api/v1/projects/{id}/workflows/{workflowId}/runs/active</c> gives the caller's own run of a workflow that
/// still waits or runs, so the editor finds it after a reload. Both are authenticated and read-only.
/// </summary>
internal static class RunLogEndpoints
{
    /// <summary>The longest run id the address accepts.</summary>
    private const int MaxRunIdLength = 64;

    /// <summary>Maps the run log endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapRunLogEndpoints(this RouteGroupBuilder api)
    {
        // A budget of their own: a page that reconnects doesn't use up what Stop and the answers to questions need.
        api.MapGet("/runs/{runId}/events", EventsAsync).RequireRateLimiting(Hosting.RateLimits.RunLog);
        api.MapGet("/projects/{id:guid}/workflows/{workflowId}/runs/active", ActiveAsync).RequireRateLimiting(Hosting.RateLimits.RunLog);
    }

    /// <summary>A run's events with their positions as ids, as every run stream sends them.</summary>
    /// <param name="entries">The run's log from a position.</param>
    /// <param name="cancellationToken">Stops the stream.</param>
    /// <returns>The server-sent events.</returns>
    public static async IAsyncEnumerable<SseItem<RunEvent>> Stream(IAsyncEnumerable<RunLogEntry> entries, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var entry in entries.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            yield return new SseItem<RunEvent>(entry.Event) { EventId = entry.Position.ToString(CultureInfo.InvariantCulture) };
        }
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, RunStreamResult>> EventsAsync(
        string runId, int? after, HttpContext context, RunLog log, CancellationToken cancellationToken)
    {
        // A reader that reconnects by itself says where it was in Last-Event-ID; the editor says it in the address.
        var from = after ?? (int.TryParse(context.Request.Headers["Last-Event-ID"], NumberStyles.None, CultureInfo.InvariantCulture, out var last) ? last : 0);
        if (from < 0)
        {
            return ApiEndpoints.FieldProblem("after", "Give the position of the last event you have, 0 or more.", "The run's events can't be read.");
        }

        if (runId.Length > MaxRunIdLength || context.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
        {
            return TypedResults.NotFound();
        }

        var reading = await log.OpenAsync(userId, runId, from, cancellationToken);
        if (reading.IsBusy)
        {
            return TypedResults.Problem(
                $"This run is already followed from {RunFeed.MaxReaders} places. Close one of them, then try again.",
                statusCode: StatusCodes.Status429TooManyRequests, title: "The run's events can't be read.");
        }

        if (reading.Read is not { } read)
        {
            return TypedResults.NotFound();
        }

        // The reader's place is freed when the response is over, however it ends.
        if (reading.Place is { } place)
        {
            context.Response.RegisterForDispose(place);
        }

        return new RunStreamResult(Stream(read(context.RequestAborted), context.RequestAborted));
    }

    private static async Task<Results<NotFound, NoContent, Ok<ActiveRunDto>>> ActiveAsync(
        Guid id, string workflowId, ClaimsPrincipal user, NeuRailDbContext db, RunLog log, RunQueue queue, CancellationToken cancellationToken)
    {
        if (workflowId.Length > WorkflowRows.MaxIdLength || !await WorkflowRows.Of(db, id, workflowId).AsNoTracking().AnyAsync(cancellationToken))
        {
            return TypedResults.NotFound();
        }

        return user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId && log.Active(userId, id, workflowId) is { } job
            ? TypedResults.Ok(new ActiveRunDto(job.RunId, ApiEndpoints.Utc(job.StartedAt), job.Request.TargetWidgetId) { Waits = queue.Waits(job) })
            : TypedResults.NoContent();
    }
}
