using System.Security.Claims;
using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Executions (R1.41, DEC-032): the workspace's stored runs at <c>/api/v1/runs</c>, newest first, filtered by project,
/// workflow and status; one run with its events for the Step Inspector; deleting one run, or every run older than a
/// date.
/// </summary>
internal static class ExecutionEndpoints
{
    /// <summary>Maps the Executions endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapExecutionEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/runs", ListAsync);
        api.MapGet("/runs/{id:guid}", GetAsync);
        api.MapDelete("/runs/{id:guid}", DeleteAsync);
        api.MapDelete("/runs", DeleteOlderAsync);
    }

    private static async Task<Results<ValidationProblem, Ok<RunPageDto>>> ListAsync(
        Guid? projectId, string? workflowId, RunStatus? status, int? page, int? pageSize, ClaimsPrincipal user, NeuRailDbContext db, RunQueue queue, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "runs") is { } problem)
        {
            return problem;
        }

        if (workflowId?.Length > WorkflowRows.MaxIdLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["workflowId"] = ["Workflow ids have at most 64 characters."] }, title: "The run list request has problems.");
        }

        var rows = db.Runs.AsNoTracking();
        if (projectId is { } project)
        {
            rows = rows.Where(run => run.ProjectId == project);
        }

        if (workflowId is { Length: > 0 })
        {
            rows = rows.Where(run => run.WorkflowId == workflowId);
        }

        if (status is { } wanted)
        {
            var stored = RunStatuses.ToRecord(wanted);
            rows = rows.Where(run => run.Status == stored);
        }

        var total = await rows.CountAsync(cancellationToken);
        var size = pageSize ?? ListPaging.DefaultPageSize;
        var served = Math.Min(page ?? 1, Math.Max(1, (total + size - 1) / size));
        var items = await Summaries(rows.OrderByDescending(run => run.StartedAt).ThenBy(run => run.Id).Skip((served - 1) * size).Take(size), db)
            .ToListAsync(cancellationToken);
        var names = await UserNames.OfAsync(db, items.Select(item => item.StartedBy), cancellationToken);

        // Where the runs that still wait or run are now (R8.18): what a waiting one waits for, whether a running one
        // waits for its starter, and whether the caller may stop it. Only this workspace's runs are asked for.
        var live = db.CurrentWorkspaceId is { } workspaceId ? queue.States(workspaceId) : new Dictionary<Guid, RunLive>();
        var caller = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return TypedResults.Ok(new RunPageDto(
            [.. items.Select(item => ToDto(item, names) is var dto && live.TryGetValue(item.Id, out var state)
                ? dto with { Waits = dto.Stage == RunStage.Queued ? state.Waits : null, Paused = state.Paused, CanStop = caller is not null && string.Equals(state.UserId, caller, StringComparison.Ordinal) }
                : dto)],
            total,
            served,
            size));
    }

    private static async Task<Results<NotFound, Ok<RunDetailDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var row = await db.Runs.AsNoTracking().FirstOrDefaultAsync(run => run.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var projectName = await db.Projects.AsNoTracking().Where(project => project.Id == row.ProjectId).Select(project => project.Name).FirstOrDefaultAsync(cancellationToken);
        var number = await db.WorkflowVersions.Where(version => version.Id == row.WorkflowVersionId).Select(version => version.Number).FirstOrDefaultAsync(cancellationToken);
        return TypedResults.Ok(new RunDetailDto(
            ToDto(
                new Summary(row.Id, row.ProjectId, projectName, row.WorkflowId, row.Status, row.TargetWidgetId, row.StartedAt, row.ElapsedMilliseconds, row.Message, row.StartedBy, row.StartedByAdministrator, row.WorkflowHash, row.Trigger, row.WorkflowVersionId is not null, number),
                await UserNames.OfAsync(db, [row.StartedBy], cancellationToken)),
            Read<Dictionary<string, string>>(row.Labels) ?? [],
            RunHistory.ReadEvents(row.Events)));
    }

    // A run that waits or runs can't be deleted: its worker still writes to its record. Stop it first (R8.11).
    private static async Task<Results<NotFound, ProblemHttpResult, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        if (await db.Runs.Where(run => run.Id == id && !RunHistory.Live.Contains(run.Status)).ExecuteDeleteAsync(cancellationToken) == 0)
        {
            return await db.Runs.AnyAsync(run => run.Id == id, cancellationToken)
                ? TypedResults.Problem(
                    title: "The run is still going.",
                    detail: "Stop it, or wait until it has finished, then delete it.",
                    statusCode: StatusCodes.Status409Conflict)
                : TypedResults.NotFound();
        }

        // A draft is kept only while a run names it (R8.6).
        await WorkflowVersions.PruneDraftsAsync(db, cancellationToken);
        await AuditAsync($"1 run ({id})", context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<ValidationProblem, Ok<RunsDeletedDto>>> DeleteOlderAsync(
        DateTime? before, Guid? projectId, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        if (before is not { } date)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["before"] = ["Give the date: runs that started before it are deleted."] }, title: "The runs can't be deleted.");
        }

        var cutoff = date.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(date, DateTimeKind.Utc) : date.ToUniversalTime();
        // Runs that still wait or run stay, however old.
        var rows = db.Runs.Where(run => run.StartedAt < cutoff && !RunHistory.Live.Contains(run.Status));
        if (projectId is { } project)
        {
            rows = rows.Where(run => run.ProjectId == project);
        }

        var deleted = await rows.ExecuteDeleteAsync(cancellationToken);
        if (deleted > 0)
        {
            await WorkflowVersions.PruneDraftsAsync(db, cancellationToken);
            var scope = projectId is { } projectScope ? $" of project {projectScope}" : string.Empty;
            await AuditAsync($"{deleted} run(s) started before {cutoff:O}{scope}", context, db, audit, cancellationToken);
        }

        return TypedResults.Ok(new RunsDeletedDto(deleted));
    }

    private static Task AuditAsync(string subject, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(AuditEventTypes.RunsDeleted, actor.UserId, db.CurrentWorkspaceId, subject), cancellationToken);
    }

    // The project name comes from the project now; a project's runs go with it, so there always is one.
    private static IQueryable<Summary> Summaries(IQueryable<RunRecord> rows, NeuRailDbContext db) =>
        rows.Select(run => new Summary(
            run.Id,
            run.ProjectId,
            db.Projects.Where(project => project.Id == run.ProjectId).Select(project => project.Name).FirstOrDefault(),
            run.WorkflowId,
            run.Status,
            run.TargetWidgetId,
            run.StartedAt,
            run.ElapsedMilliseconds,
            run.Message,
            run.StartedBy,
            run.StartedByAdministrator,
            run.WorkflowHash,
            run.Trigger,
            run.WorkflowVersionId != null,
            db.WorkflowVersions.Where(version => version.Id == run.WorkflowVersionId).Select(version => version.Number).FirstOrDefault()));

    private static RunSummaryDto ToDto(Summary run, IReadOnlyDictionary<string, string> names) => new(
        run.Id,
        run.ProjectId,
        run.ProjectName ?? string.Empty,
        run.WorkflowId,
        RunStatuses.ToRun(run.Status),
        run.TargetWidgetId,
        ApiEndpoints.Utc(run.StartedAt),
        run.ElapsedMilliseconds,
        run.Message)
    {
        // Who started it (R4.11): the name is read now, for a user of this workspace; the row keeps the id (Q8).
        StartedBy = run.StartedBy is { } userId ? names.GetValueOrDefault(userId) : null,
        StartedByAdministrator = run.StartedByAdministrator,
        WorkflowHash = run.WorkflowHash,
        Trigger = run.Trigger,

        // The version the run used (R8.7): its number, or that it ran changes that weren't saved.
        WorkflowVersion = run.VersionNumber,
        UnsavedChanges = run.HasVersion && run.VersionNumber is null,

        // Where the run is: a run that still waits or runs, or that the server stopped with, isn't a cancelled one.
        Stage = run.Status switch
        {
            RunRecordStatus.Queued => RunStage.Queued,
            RunRecordStatus.Running => RunStage.Running,
            RunRecordStatus.Interrupted => RunStage.Interrupted,
            _ => RunStage.Finished,
        },
    };

    // Stored by RunHistory, so only a database changed outside NeuRail fails here: show the run without that part.
    private static T? Read<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Summary(
        Guid Id, Guid ProjectId, string? ProjectName, string WorkflowId, RunRecordStatus Status, string? TargetWidgetId, DateTime StartedAt, long ElapsedMilliseconds, string? Message,
        string? StartedBy, bool? StartedByAdministrator, string? WorkflowHash, string? Trigger, bool HasVersion, int? VersionNumber);
}
