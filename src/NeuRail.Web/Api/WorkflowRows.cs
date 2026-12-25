using NeuRail.Infrastructure.Data;

namespace NeuRail.Web.Api;

/// <summary>
/// The one place a stored workflow is found, made and written (Iteration 8 revisit), so that every way a workflow's
/// document changes (a new project, an import, a template, a duplicate, a save) goes through the same lines.
/// </summary>
internal static class WorkflowRows
{
    /// <summary>The longest workflow id an address accepts; ids have at most 64 characters.</summary>
    public const int MaxIdLength = RunRecord.MaxWorkflowIdLength;

    /// <summary>A project's workflow in the caller's workspace; empty for an id longer than <see cref="MaxIdLength"/>.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow's id within it, as the address gives it.</param>
    /// <returns>The query: at most one row, tracked unless the caller says otherwise.</returns>
    public static IQueryable<ProjectWorkflow> Of(NeuRailDbContext db, Guid projectId, string workflowId) =>
        db.Workflows.Where(row => workflowId.Length <= MaxIdLength && row.ProjectId == projectId && row.WorkflowId == workflowId);

    /// <summary>A new workflow row at version 1.</summary>
    /// <param name="projectId">The project it belongs to.</param>
    /// <param name="workflowId">Its id within the project.</param>
    /// <param name="document">Its canonical JSON.</param>
    /// <param name="now">The time (UTC).</param>
    /// <param name="userId">Who makes it, if known.</param>
    /// <returns>The row, not yet added to the database.</returns>
    public static ProjectWorkflow New(Guid projectId, string workflowId, string document, DateTime now, string? userId) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        WorkflowId = workflowId,
        Document = document,
        Version = 1,
        UpdatedAt = now,
        UpdatedBy = userId,
    };

    /// <summary>A save: the new document, the next version, and who saved it when.</summary>
    /// <param name="row">The stored workflow.</param>
    /// <param name="document">Its new canonical JSON.</param>
    /// <param name="now">The time (UTC).</param>
    /// <param name="userId">Who saves it, if known.</param>
    public static void Save(ProjectWorkflow row, string document, DateTime now, string? userId)
    {
        row.Document = document;
        row.Version++;
        row.UpdatedAt = now;
        row.UpdatedBy = userId;
    }

    /// <summary>Replaces the document of a row that was made in this same request, such as a copy whose file ids changed.</summary>
    /// <param name="row">The new workflow.</param>
    /// <param name="document">Its canonical JSON.</param>
    public static void Replace(ProjectWorkflow row, string document) => row.Document = document;
}
