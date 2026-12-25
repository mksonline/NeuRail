using System.Security.Claims;
using NeuRail.Core.Runs;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// Run control (R3.2, DEC-081): <c>POST /api/v1/runs/{runId}/step</c> (step over), <c>…/step-into</c> and
/// <c>…/continue</c> for a live run that stops at breakpoints, and <c>…/stop</c> for any run that waits or runs (R8.11). Authenticated and antiforgery-checked
/// like every <c>/api/v1</c> request. Only the user who started the run, in the same workspace, finds it (owner decision
/// Q3): anyone else gets 404, since run ids aren't secrets. Step, step into and continue need the run to be waiting at a
/// breakpoint (409 otherwise). The run's own stream reports the pause ending, and a stop as the run's end.
/// <c>POST …/approvals/{approvalId}</c> answers a widget that asks before it acts (R7.7, DEC-141), found by the same
/// person only; no other command answers it.
/// </summary>
internal static class RunControlEndpoints
{
    /// <summary>The longest run id the address accepts; the engine's ids have 32 characters.</summary>
    private const int MaxRunIdLength = 64;

    /// <summary>Maps the run control endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapRunControlEndpoints(this RouteGroupBuilder api)
    {
        // One budget for every command of a paused run, continue with edits included (R4.7): that one runs the checks
        // of a run's start each time.
        api = api.MapGroup(string.Empty).RequireRateLimiting(Hosting.RateLimits.RunControl);
        api.MapPost("/runs/{runId}/step", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.StepOver()));
        api.MapPost("/runs/{runId}/step-into", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.StepInto()));
        api.MapPost("/runs/{runId}/continue", (string runId, ClaimsPrincipal user, NeuRailDbContext db, RunRegistry runs) =>
            Command(runId, user, db, runs, control => control.Continue()));
        api.MapPost("/runs/{runId}/continue-with-edits", ContinueWithEdits);
        api.MapPost("/runs/{runId}/approvals/{approvalId}", AnswerAsync);
        api.MapPost("/runs/{runId}/stop", Stop);
    }

    // Stop is a command on the run (R8.11), whether it waits, runs or is paused: the only way to end a run early, now
    // that closing its page doesn't. Its starter finds it, in their workspace; anyone else gets 404.
    private static Results<NotFound, NoContent> Stop(string runId, ClaimsPrincipal user, NeuRailDbContext db, RunQueue queue)
    {
        if (runId.Length > MaxRunIdLength
            || db.CurrentWorkspaceId is not { } workspaceId
            || user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId
            || queue.Find(workspaceId, userId, runId) is not { } job)
        {
            return TypedResults.NotFound();
        }

        job.Stop();
        return TypedResults.NoContent();
    }

    // The answer to one question. Its audit record comes first, so nothing is ever done on a yes that isn't on record;
    // an answer that then comes too late gets a second record saying so.
    private static async Task<Results<NotFound, ProblemHttpResult, ValidationProblem, NoContent>> AnswerAsync(
        string runId, string approvalId, ApprovalAnswerDto input, HttpContext context, NeuRailDbContext db, RunRegistry runs, AuditLog audit)
    {
        if (runId.Length > MaxRunIdLength
            || db.CurrentWorkspaceId is not { } workspaceId
            || context.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId
            || runs.Find(workspaceId, userId, runId) is not { } control)
        {
            return TypedResults.NotFound();
        }

        if (input?.Allow is not { } allow)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["allow"] = ["Say whether it may: true or false."] });
        }

        if (control.Asking is not { } question || !string.Equals(question.Id, approvalId, StringComparison.Ordinal))
        {
            return NotAsking();
        }

        await RecordAsync(tooLate: false);
        if (control.Answer(question.Id, allow))
        {
            return TypedResults.NoContent();
        }

        await RecordAsync(tooLate: true);
        return NotAsking();

        Task RecordAsync(bool tooLate)
        {
            var subject = runs.FindSubject(workspaceId, userId, runId);
            return audit.WriteAsync(
                ApiEndpoints.Lifecycle(AuditEventTypes.RunApproval, context, db, $"{subject?.ProjectId}/{subject?.Workflow.Id}", new()
                {
                    ["run"] = runId,
                    ["widget"] = question.WidgetId,
                    ["tool"] = question.Name,
                    ["question"] = question.Id,
                    ["allowed"] = allow,
                    ["tooLate"] = tooLate,
                }),
                CancellationToken.None);
        }

        static ProblemHttpResult NotAsking() => TypedResults.Problem(
            title: "The run isn't waiting for this answer.",
            detail: "It may have been answered, timed out or stopped already; the run's stream shows where it is.",
            statusCode: StatusCodes.Status409Conflict);
    }

    // Continue with my edits (DEC-091): only the run's starter, only at a pause before a widget (409 otherwise); refused
    // properties give 400 with their issues, and the run stays paused. The API group limits the body's size.
    // The edited workflow gets the checks a run gets before it starts (security review, Iteration 3 close): without them
    // an edit at a pause could name a hosted credential for Confidential data, or a tool or query the start had refused.
    // An accepted edit is kept as the run's workflow, so the next edit builds on it, and audited with the hash of the
    // workflow as it now runs (security review, Iteration 4 close).
    private static async Task<Results<NotFound, ProblemHttpResult, ValidationProblem, NoContent>> ContinueWithEdits(
        string runId, ContinueEditsDto input, HttpContext context, NeuRailDbContext db, RunRegistry runs, RunChecks checks, AuditLog audit, CancellationToken cancellationToken)
    {
        if (input?.Properties is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["properties"] = ["Send the widget's properties."] });
        }

        var user = context.User;
        RunPaused? at = null;
        (Guid Workspace, string User, RunSubject Subject)? kept = null;
        if (runId.Length <= MaxRunIdLength
            && db.CurrentWorkspaceId is { } workspaceId
            && user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId
            && runs.Find(workspaceId, userId, runId) is { Paused: { } paused })
        {
            if (runs.FindSubject(workspaceId, userId, runId) is not { } subject)
            {
                return TypedResults.Problem(
                    title: "This run can't take edits.",
                    detail: "Continue it as it is, or stop it and run again with your changes.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            at = paused;
            var edited = subject.Workflow with
            {
                Widgets = [.. subject.Workflow.Widgets.Select(node => string.Equals(node.Id, paused.WidgetId, StringComparison.Ordinal) ? node with { Properties = (System.Text.Json.Nodes.JsonObject)input.Properties.DeepClone() } : node)],
            };
            var refused = await checks.BeforeRunAsync(edited, subject.ProjectId, subject.Configuration, cancellationToken);
            if (refused.Count > 0)
            {
                return Refused(refused);
            }

            kept = (workspaceId, userId, subject with { Workflow = edited });
        }

        IReadOnlyList<Core.Validation.ValidationIssue> errors = [];
        var result = Command(runId, user, db, runs, control => control.Continue(input.Properties, out errors, at));
        switch (result.Result)
        {
            case ProblemHttpResult when errors.Count > 0:
                return Refused(errors);
            case NotFound notFound:
                return notFound;
            case ProblemHttpResult problem:
                return problem;
        }

        if (kept is { } edit && at is not null)
        {
            runs.UpdateSubject(edit.Workspace, edit.User, runId, edit.Subject);
            await audit.WriteAsync(
                ApiEndpoints.Lifecycle(AuditEventTypes.RunEdited, context, db, $"{edit.Subject.ProjectId}/{edit.Subject.Workflow.Id}", new()
                {
                    ["run"] = runId,
                    ["widget"] = at.WidgetId,
                    ["hash"] = WorkflowHash.Of(edit.Subject.Workflow),
                }),
                CancellationToken.None);
        }

        return TypedResults.NoContent();
    }

    private static ValidationProblem Refused(IReadOnlyList<Core.Validation.ValidationIssue> issues) => TypedResults.ValidationProblem(
        issues.GroupBy(issue => issue.Path is null ? "properties" : $"properties.{issue.Path}", StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(issue => issue.Message).ToArray(), StringComparer.Ordinal),
        title: "Those properties can't be used.",
        detail: "The run is still paused: fix them and continue again.");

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
