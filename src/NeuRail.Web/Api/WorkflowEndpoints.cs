using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// A project's workflows for the editor: <c>/api/v1/projects/{id}/workflows/{workflowId}</c>. Saves are checked
/// against the stored version (optimistic concurrency, R1.14), validated by Core's <see cref="WorkflowSerializer"/>
/// and stored in its canonical form (DEC-006).
/// </summary>
internal static class WorkflowEndpoints
{
    /// <summary>The longest workflow id the address accepts; ids have at most 64 characters.</summary>
    private const int MaxIdLength = 64;

    /// <summary>Maps the workflow endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; a saved workflow may be as large as an imported project.</param>
    public static void MapWorkflowEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapGet("/projects/{id:guid}/workflows/{workflowId}", GetAsync);
        api.MapPut("/projects/{id:guid}/workflows/{workflowId}", SaveAsync)
            .RequireRateLimiting(Hosting.RateLimits.Save)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<WorkflowDto>>> GetAsync(
        Guid id, string workflowId, NeuRailDbContext db, WorkflowReading reading, CancellationToken cancellationToken)
    {
        if (workflowId.Length > MaxIdLength
            || await db.Workflows.AsNoTracking().FirstOrDefaultAsync(row => row.ProjectId == id && row.WorkflowId == workflowId, cancellationToken) is not { } row)
        {
            return TypedResults.NotFound();
        }

        // Saves are validated, so only a document changed outside NeuRail can fail here; say so instead of a 500.
        var read = WorkflowSerializer.Read(row.Document, reading.Options());
        return read.Workflow is { } document
            ? TypedResults.Ok(new WorkflowDto(row.Version, ApiEndpoints.Utc(row.UpdatedAt), document)
            {
                // No version change is silent (R4.17): the editor lists what opening upgraded, until it is saved.
                Upgrades = [.. read.Issues.Where(issue => issue.Code == Core.Validation.IssueCodes.WidgetMigrated).Select(issue => CheckIssueDto.Of(document, issue))],
            })
            : TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored workflow can't be read.",
                detail: "The workflow stored for this project was changed outside NeuRail and has errors. Import a good copy of the project.");
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Ok<WorkflowSavedDto>>> SaveAsync(
        Guid id, string workflowId, WorkflowSaveDto input, HttpContext context, NeuRailDbContext db, NeuRailLimits limits, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (workflowId.Length > MaxIdLength
            || await db.Workflows.FirstOrDefaultAsync(row => row.ProjectId == id && row.WorkflowId == workflowId, cancellationToken) is not { } row
            || await db.Projects.FirstOrDefaultAsync(project => project.Id == id, cancellationToken) is not { } project)
        {
            return TypedResults.NotFound();
        }

        if (input.Document is null)
        {
            return Problem(new() { ["document"] = ["Send the workflow."] });
        }

        if (input.Document.Id != workflowId)
        {
            return Problem(new() { ["document.id"] = [$"The workflow's id must be \"{workflowId}\", as in the address."] });
        }

        var text = WorkflowSerializer.Write(input.Document);
        var read = WorkflowSerializer.Read(text, new ProjectReadOptions { MaxBytes = limits.ImportBytes });
        if (!read.Succeeded)
        {
            return Problem(read.Issues
                .Where(issue => issue.Severity == Core.Validation.IssueSeverity.Error)
                .GroupBy(issue => "document" + (issue.Path is { Length: > 0 } path ? "." + path : string.Empty))
                .ToDictionary(group => group.Key, group => group.Select(issue => $"{issue.Message} {issue.Recommendation}".Trim()).ToArray()));
        }

        if (row.Version != input.Version)
        {
            return Conflict();
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        row.Document = text;
        row.Version++;
        row.UpdatedAt = now;
        project.UpdatedAt = now;
        row.UpdatedBy = project.UpdatedBy = ApiEndpoints.Actor(context).UserId;
        try
        {
            // The event is saved with the workflow (R4.10): ids, the new version and the workflow's hash, never its content.
            await audit.WriteAsync(
                ApiEndpoints.Lifecycle(AuditEventTypes.WorkflowSaved, context, db, $"{id}/{workflowId}", new() { ["version"] = row.Version, ["hash"] = WorkflowHash.Of(text) }),
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another save took the same version between the read and this write.
            return Conflict();
        }

        return TypedResults.Ok(new WorkflowSavedDto(row.Version, ApiEndpoints.Utc(now)));
    }

    private static ValidationProblem Problem(Dictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors, title: "The workflow has problems.");

    private static ProblemHttpResult Conflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The workflow changed elsewhere.",
        detail: "This workflow was saved from another tab or device after you opened it. Reload to see the latest version; your unsaved changes here would be lost.");
}
