using System.Security.Claims;
using NeuRail.Engine;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// Run control (R3.2, DEC-081): <c>POST /api/v1/runs/{runId}/step</c> (step over), <c>…/step-into</c>,
/// <c>…/continue</c> and <c>…/stop</c> for a live run that stops at breakpoints. Authenticated and antiforgery-checked
/// like every <c>/api/v1</c> request. Only the user who started the run, in the same workspace, finds it (owner decision
/// Q3): anyone else gets 404, since run ids aren't secrets. Step, step into and continue need the run to be waiting at a
/// breakpoint (409 otherwise); stop works on any live run. The run's own stream reports the pause ending.
/// </summary>
internal static class RunControlEndpoints
{
    /// <summary>The longest run id the address accepts; the engine's ids have 32 characters.</summary>
    private const int MaxRunIdLength = 64;

    /// <summary>Maps the run control endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapRunControlEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/runs/{runId}/step", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.StepOver()));
        api.MapPost("/runs/{runId}/step-into", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.StepInto()));
        api.MapPost("/runs/{runId}/continue", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.Continue()));
        api.MapPost("/runs/{runId}/stop", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control =>
            {
                control.Stop();
                return true;
            }));
    }

    private static Results<NotFound, ProblemHttpResult, NoContent> Command(
        string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs, Func<RunControl, bool> command)
    {
        if (runId.Length > MaxRunIdLength
            || db.CurrentWorkspaceId is not { } workspaceId
            || user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId
            || runs.Find(workspaceId, userId, runId) is not { } control)
        {
            return TypedResults.NotFound();
        }

        return command(control)
            ? TypedResults.NoContent()
            : TypedResults.Problem(
                title: "The run isn't waiting at a breakpoint.",
                detail: "It may have moved on or finished already; its stream shows where it is.",
                statusCode: StatusCodes.Status409Conflict);
    }
}
