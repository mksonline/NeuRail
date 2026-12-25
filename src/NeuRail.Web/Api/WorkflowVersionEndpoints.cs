using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// A workflow's history (R8.5, DEC-153) at <c>/api/v1/projects/{id}/workflows/{workflowId}/versions</c>: the list,
/// one version with its workflow, and restore, which saves the old content as a new version. Every query goes through
/// the caller's workspace; another workspace's project answers 404.
/// </summary>
internal static class WorkflowVersionEndpoints
{
    /// <summary>Maps the history endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapWorkflowVersionEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/projects/{id:guid}/workflows/{workflowId}/versions", ListAsync);
        api.MapGet("/projects/{id:guid}/workflows/{workflowId}/versions/{number:int}", GetAsync);
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/versions/{number:int}/restore", RestoreAsync)
            .RequireRateLimiting(Hosting.RateLimits.Save);
    }

    private static async Task<Results<NotFound, Ok<WorkflowHistoryDto>>> ListAsync(
        Guid id, string workflowId, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (await WorkflowRows.Of(db, id, workflowId).AsNoTracking().Select(row => row.Document).FirstOrDefaultAsync(cancellationToken) is not { } stored)
        {
            return TypedResults.NotFound();
        }

        var versions = WorkflowVersions.Of(db, id, workflowId).AsNoTracking();
        var rows = await versions
            .OrderByDescending(version => version.Number)
            .Take(WorkflowHistoryDto.MaxListed)
            .Select(version => new Row(version.Number!.Value, version.Hash, version.CreatedAt, version.CreatedBy, version.RestoredFrom))
            .ToListAsync(cancellationToken);
        var names = await UserNames.OfAsync(db, rows.Select(row => row.CreatedBy), cancellationToken);
        var current = await CurrentAsync(versions, stored, cancellationToken);
        return TypedResults.Ok(new WorkflowHistoryDto(
            [.. rows.Select(row => ToDto(row, names, current))],
            rows.Count < WorkflowHistoryDto.MaxListed ? rows.Count : await versions.CountAsync(cancellationToken)));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<WorkflowVersionDetailDto>>> GetAsync(
        Guid id, string workflowId, int number, NeuRailDbContext db, WorkflowReading reading, CancellationToken cancellationToken)
    {
        if (await WorkflowRows.Of(db, id, workflowId).AsNoTracking().Select(row => row.Document).FirstOrDefaultAsync(cancellationToken) is not { } stored
            || await WorkflowVersions.Of(db, id, workflowId).AsNoTracking().FirstOrDefaultAsync(row => row.Number == number, cancellationToken) is not { } version)
        {
            return TypedResults.NotFound();
        }

        // Read as the editor opens a stored workflow, older widgets upgraded, so two versions compare like with like.
        if (WorkflowSerializer.Read(version.Document, reading.Options(int.MaxValue)).Workflow is not { } document)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored version can't be read.",
                detail: "This version was changed outside NeuRail and has errors.");
        }

        var names = await UserNames.OfAsync(db, [version.CreatedBy], cancellationToken);
        var row = new Row(version.Number!.Value, version.Hash, version.CreatedAt, version.CreatedBy, version.RestoredFrom);
        var current = await CurrentAsync(WorkflowVersions.Of(db, id, workflowId).AsNoTracking(), stored, cancellationToken);
        return TypedResults.Ok(new WorkflowVersionDetailDto(ToDto(row, names, current), document));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<WorkflowSavedDto>>> RestoreAsync(
        Guid id, string workflowId, int number, WorkflowRestoreDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await WorkflowRows.Of(db, id, workflowId).FirstOrDefaultAsync(cancellationToken) is not { } row
            || await db.Projects.FirstOrDefaultAsync(project => project.Id == id, cancellationToken) is not { } project
            || await WorkflowVersions.Of(db, id, workflowId).AsNoTracking().FirstOrDefaultAsync(version => version.Number == number, cancellationToken) is not { } version)
        {
            return TypedResults.NotFound();
        }

        if (row.Version != input.Version)
        {
            return WorkflowEndpoints.Conflict();
        }

        // A restore is a save of the old content (R8.5): the history only grows, and what was current stays in it.
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = ApiEndpoints.Actor(context).UserId;
        var made = await WorkflowVersions.ForSaveAsync(db, row, version.Hash, version.Document, now, userId, number, cancellationToken);
        WorkflowRows.Save(row, version.Document, now, userId);
        project.UpdatedAt = now;
        project.UpdatedBy = userId;
        try
        {
            await audit.WriteAsync(
                ApiEndpoints.Lifecycle(
                    AuditEventTypes.WorkflowSaved,
                    context,
                    db,
                    $"{id}/{workflowId}",
                    new() { ["version"] = row.Version, ["hash"] = WorkflowHash.Of(version.Document), ["number"] = made?.Number, ["restoredFrom"] = number }),
                cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(exception))
        {
            // Another save or restore took the same stored version, or the same number, between the read and this write.
            return WorkflowEndpoints.Conflict();
        }

        return TypedResults.Ok(new WorkflowSavedDto(row.Version, ApiEndpoints.Utc(now)));
    }

    // The newest version with the stored workflow's content: after a restore that is the new one, not the one restored.
    private static async Task<int?> CurrentAsync(IQueryable<WorkflowVersion> versions, string stored, CancellationToken cancellationToken)
    {
        var hash = WorkflowVersions.HashOf(stored);
        return await versions.Where(version => version.Hash == hash).MaxAsync(version => version.Number, cancellationToken);
    }

    private static WorkflowVersionDto ToDto(Row row, IReadOnlyDictionary<string, string> names, int? current) =>
        new(row.Number, ApiEndpoints.Utc(row.CreatedAt), row.CreatedBy is { } userId ? names.GetValueOrDefault(userId) : null)
        {
            RestoredFrom = row.RestoredFrom,
            Current = row.Number == current,
        };

    private sealed record Row(int Number, string Hash, DateTime CreatedAt, string? CreatedBy, int? RestoredFrom);
}
