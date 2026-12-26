using System.Security.Claims;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Engine;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Runs: <c>POST /api/v1/projects/{id}/workflows/{workflowId}/runs</c> runs the workflow the editor sends, unsaved
/// changes included, and streams its <see cref="RunEvent"/>s as server-sent events (DEC-009, DEC-020), one JSON event
/// per <c>data:</c> line. The request is saved and queued before anything runs (R8.8), and a worker runs it (R8.9):
/// closing the connection ends the stream, not the run (R8.10); <c>POST /api/v1/runs/{runId}/stop</c> stops it.
/// A run over a cap waits its turn (R8.17): the answer's headers (<see cref="RunWaits"/>) name the run and what it waits for.
/// Every run is stored for Executions (R1.41).
/// <c>POST …/check</c> is the Check button (R1.24, R1.58): the issues a run would raise, a cost estimate and the
/// widgets with a newer version, without running anything.
/// </summary>
internal static class RunEndpoints
{
    /// <summary>Maps the run and Check endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; a run's workflow may be as large as an imported project.</param>
    public static void MapRunEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/runs", RunAsync)
            .RequireRateLimiting(RateLimits.Runs)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/check", CheckAsync)
            .RequireRateLimiting(RateLimits.Check)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
    }

    // A run is a saved request (R8.8): it is checked and stored here, with who asked read from the signed-in caller,
    // then waits for the run worker. The answer follows the run's events and ends when the run is stored; closing the
    // connection only ends the answer, never the run (R8.10).
    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, RunStreamResult>> RunAsync(
        Guid id,
        string workflowId,
        RunRequestDto input,
        HttpContext context,
        NeuRailDbContext db,
        NeuRailLimits limits,
        RunHistory history,
        IWidgetCatalog catalog,
        RunQueue queue,
        TimeProvider time,
        WorkflowReading reading,
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure, _) = await ReadAsync(id, workflowId, input.Document, db, limits, reading, catalog, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        if (RunRequestGuard.Problem(input, workflow!, catalog) is { } problem)
        {
            return Problem(problem.Field, problem.Message);
        }

        // A run started in the editor with "Stop at breakpoints" pauses at its breakpoints (DEC-081, Q4); others never do.
        // A run with a widget that may ask before it acts (R7.7) has somebody to answer either way: the person who started it.
        // Both need a place among the runs that may wait for a person before they start (R8.17).
        var workspace = db.CurrentWorkspaceId!.Value;
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var stopsAtBreakpoints = input.StopAtBreakpoints && workflow!.Widgets.Any(widget => widget.Breakpoints is { Count: > 0 });

        // Who runs it is the signed-in caller, here and nowhere else: nothing in the request's body names a person, a
        // workspace or a role (R8.9).
        var actor = new RunActor(userId, ApiEndpoints.IsAdministrator(context.User), Infrastructure.Audit.RunTriggers.Editor);
        var job = new RunJob(Guid.NewGuid(), workspace, id, actor, workflow!, configuration, RunRequest.Of(input))
        {
            MayWait = stopsAtBreakpoints || workflow!.Widgets.Any(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.MayAsk(node.Properties, configuration?.Agents)),
            StartedAt = time.GetUtcNow().UtcDateTime,
            StartedTimestamp = time.GetTimestamp(),
        };
        switch (queue.TryHold(job))
        {
            case RunRefusal.UserFull:
                job.Dispose();
                return Problem("document", $"You already have {limits.MaxLiveRunsPerUser} runs waiting or running. Wait for one to finish, or stop one in Executions, then run again.");
            case RunRefusal.ServerFull:
                job.Dispose();
                return TypedResults.Problem(
                    "The server already has as many runs waiting as it keeps. Try again in a moment.",
                    statusCode: StatusCodes.Status429TooManyRequests, title: "The workflow can't run now.");
        }

        try
        {
            await history.AcceptAsync(job, cancellationToken);
        }
        catch
        {
            // A run whose request or start can't be recorded doesn't start, and what it held is freed.
            queue.Release(job);
            throw;
        }

        // The stream starts with the run's id, so its starter can stop it before its first event, and with what it
        // waits for when it is over a cap (R8.17): it then starts when a place is free.
        var waits = queue.Enqueue(job);
        context.Response.Headers[RunWaits.RunIdHeader] = job.RunId;
        if (waits is not null)
        {
            context.Response.Headers[RunWaits.WaitsHeader] = waits;
        }

        // The run's own reader (R8.14): each event goes out with its position, as the run log's endpoint sends it.
        return new RunStreamResult(RunLogEndpoints.Stream(job.Feed.ReadAsync(0, context.RequestAborted), context.RequestAborted));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<CheckResultDto>>> CheckAsync(
        Guid id,
        string workflowId,
        CheckRequestDto input,
        NeuRailDbContext db,
        IWidgetCatalog catalog,
        NeuRailLimits limits,
        RunChecks checks,
        CostEstimator estimator,
        WorkflowReading reading,
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure, upgraded) = await ReadAsync(id, workflowId, input.Document, db, limits, reading, catalog, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        // Check lists what the read upgraded, in the migration's words (R4.17), before its own findings.
        // The answer keeps Check's cap on issues (docs/SECURITY.md, input and output).
        List<ValidationIssue> issues = [.. upgraded, .. await checks.CheckAsync(workflow!, id, configuration, cancellationToken)];
        ProjectReadOptions.Default.CapIssues(issues);
        var estimate = await estimator.EstimateAsync(id, workflow!, configuration, cancellationToken);

        // The canvas sends the versions it shows; a widget type with a newer version can be upgraded (R1.24).
        var upgrades = input.Document.Widgets
            .Where(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && node.Version < descriptor.Version)
            .Select(node => new WidgetUpgradeDto(node.Id, node.Version, catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.Version : node.Version))
            .ToList();
        return TypedResults.Ok(new CheckResultDto(
            [.. issues.Select(issue => issue.In(workflow!))],
            estimate,
            upgrades)
        {
            Previews = checks.Previews(workflow!),
        });
    }

    // The same checks as a save: what can't be saved can't run or be checked either. Older widgets are upgraded first
    // (DEC-099), as when a stored workflow opens, so a document from before a widget's new version still runs.
    private static async Task<(WorkflowDocument? Workflow, ProjectConfiguration? Configuration, Failure? Failure, IReadOnlyList<ValidationIssue> Upgraded)> ReadAsync(
        Guid id, string workflowId, WorkflowDocument? document, NeuRailDbContext db, NeuRailLimits limits, WorkflowReading reading, IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        if (!await WorkflowRows.Of(db, id, workflowId).AsNoTracking().AnyAsync(cancellationToken))
        {
            return (null, null, new Failure(TypedResults.NotFound()), []);
        }

        if (document is null)
        {
            return (null, null, new Failure(Problem("document", "Send the workflow.")), []);
        }

        if (document.Id != workflowId)
        {
            return (null, null, new Failure(Problem("document.id", $"The workflow's id must be \"{workflowId}\", as in the address.")), []);
        }

        var configuration = ProjectConfigurations.Read(
            await db.Projects.AsNoTracking().Where(row => row.Id == id).Select(row => row.Configuration).FirstOrDefaultAsync(cancellationToken));
        var read = WorkflowSerializer.Read(WorkflowSerializer.Write(document), await reading.OptionsAsync(db, configuration?.Agents, limits.ImportBytes, cancellationToken));
        if (read.Workflow is not { } workflow)
        {
            var error = read.Issues.First(issue => issue.Severity == IssueSeverity.Error);
            return (null, null, new Failure(Problem("document" + (error.Path is { Length: > 0 } path ? "." + path : string.Empty), $"{error.Message} {error.Recommendation}".Trim())), []);
        }

        // The agents an upgrade made of older widgets' settings aren't stored until the workflow is saved (DEC-104, DEC-172).
        configuration = await ProjectAgents.EffectiveAsync(db, reading, catalog, id, workflow, configuration, read.Agents, cancellationToken);
        return (workflow, configuration, null, [.. read.Issues.Where(issue => issue.Code == IssueCodes.WidgetMigrated)]);
    }

    private static ValidationProblem Problem(string field, string message) => ApiEndpoints.FieldProblem(field, message, "The workflow can't run.");

    /// <summary>Why a request's workflow can't be read: a 404 or a 400.</summary>
    /// <param name="Result">The answer to send.</param>
    private sealed record Failure(IResult Result);
}
