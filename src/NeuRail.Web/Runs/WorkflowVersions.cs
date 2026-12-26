using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// A workflow's versions (R8.4 to R8.6, DEC-153): the one place a version is made, at a save, at a restore and for a
/// run. A version is named by the hash of its content, which leaves the view (pan, zoom and collapsed cards) out, so a save that only
/// moved the view makes none. Nothing here saves: the caller saves the version with the row or the run it belongs to,
/// in one write.
/// </summary>
internal static class WorkflowVersions
{
    /// <summary>The hash that names a workflow's content: its canonical JSON without the view, as a SHA-256 in hex.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <returns>64 hex characters.</returns>
    public static string HashOf(WorkflowDocument workflow) => WorkflowHash.Of(workflow with
    {
        Viewport = null,
        Widgets = [.. workflow.Widgets.Select(widget => widget.Collapsed ? widget with { Collapsed = false } : widget)],
    });

    /// <summary>The content hash of a stored workflow, or none when its text can't be read.</summary>
    /// <param name="canonicalJson">The stored text.</param>
    /// <returns>The hash, or <see langword="null"/>.</returns>
    public static string? HashOf(string canonicalJson) => Read(canonicalJson) is { } workflow ? HashOf(workflow) : null;

    /// <summary>A workflow's numbered versions, in the caller's workspace.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow's id within it.</param>
    /// <returns>The query.</returns>
    public static IQueryable<WorkflowVersion> Of(NeuRailDbContext db, Guid projectId, string workflowId) =>
        db.WorkflowVersions.Where(version => version.ProjectId == projectId && version.WorkflowId == workflowId && version.Number != null);

    /// <summary>
    /// The version a save makes: none when the content is the latest version's, a draft that gets its number when a run
    /// already ran this content, a new version otherwise. Call it before the row takes the new document: a workflow
    /// from before versions keeps what was stored as its first version.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="row">The stored workflow, still holding the document this save replaces.</param>
    /// <param name="hash">The new content's hash.</param>
    /// <param name="document">The new canonical JSON.</param>
    /// <param name="now">The time (UTC).</param>
    /// <param name="userId">Who saves, if known.</param>
    /// <param name="restoredFrom">The number of the version being restored, or none for an ordinary save.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The version made, added to the database but not saved; <see langword="null"/> when the save made none.</returns>
    public static async Task<WorkflowVersion?> ForSaveAsync(
        NeuRailDbContext db, ProjectWorkflow row, string hash, string document, DateTime now, string? userId, int? restoredFrom, CancellationToken cancellationToken)
    {
        var latest = await Of(db, row.ProjectId, row.WorkflowId)
            .OrderByDescending(version => version.Number)
            .Select(version => new Latest(version.Number!.Value, version.Hash))
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null && Read(row.Document) is { } stored)
        {
            // The first save since versions exist: what was stored is where the history starts, unless it was empty.
            latest = new Latest(0, HashOf(stored));
            if (stored.Widgets.Count > 0)
            {
                db.WorkflowVersions.Add(New(row.ProjectId, row.WorkflowId, 1, latest.Hash, row.Document, row.UpdatedAt, row.UpdatedBy));
                latest = latest with { Number = 1 };
            }
        }

        if (latest?.Hash == hash)
        {
            return null;
        }

        var number = (latest?.Number ?? 0) + 1;
        var draft = await db.WorkflowVersions
            .Where(version => version.ProjectId == row.ProjectId && version.WorkflowId == row.WorkflowId && version.Number == null && version.Hash == hash)
            .OrderBy(version => version.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (draft is null)
        {
            draft = New(row.ProjectId, row.WorkflowId, number, hash, document, now, userId);
            db.WorkflowVersions.Add(draft);
        }
        else
        {
            // The runs that ran these unsaved changes now name a numbered version (R8.6).
            draft.Number = number;
            draft.Document = document;
            draft.CreatedAt = now;
            draft.CreatedBy = userId;
        }

        draft.RestoredFrom = restoredFrom;
        return draft;
    }

    /// <summary>
    /// The version a run names (R8.6): the numbered version with this content if there is one, the stored workflow as
    /// its first version when it has none yet, otherwise a draft, which is the unsaved workflow as it ran.
    /// </summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="projectId">The project that runs.</param>
    /// <param name="workflow">The workflow that runs.</param>
    /// <param name="now">The time (UTC).</param>
    /// <param name="userId">Who runs it, if known.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The version: one that exists, or a new one added to the database but not saved.</returns>
    public static async Task<WorkflowVersion> ForRunAsync(
        NeuRailDbContext db, Guid projectId, WorkflowDocument workflow, DateTime now, string? userId, CancellationToken cancellationToken)
    {
        var hash = HashOf(workflow);
        var known = await db.WorkflowVersions
            .Where(version => version.ProjectId == projectId && version.WorkflowId == workflow.Id && version.Hash == hash)
            .OrderByDescending(version => version.Number != null)
            .ThenByDescending(version => version.Number)
            .ThenBy(version => version.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (known is not null)
        {
            return known;
        }

        // What is stored and has no version yet (a workflow from before versions, an import, a template) is version 1.
        var stored = await db.Workflows.AsNoTracking()
            .Where(row => row.ProjectId == projectId && row.WorkflowId == workflow.Id)
            .Select(row => new { row.Document, row.UpdatedAt, row.UpdatedBy })
            .FirstOrDefaultAsync(cancellationToken);
        var version = stored is not null && HashOf(stored.Document) == hash && !await Of(db, projectId, workflow.Id).AnyAsync(cancellationToken)
            ? New(projectId, workflow.Id, 1, hash, stored.Document, stored.UpdatedAt, stored.UpdatedBy)
            : New(projectId, workflow.Id, null, hash, WorkflowSerializer.Write(workflow), now, userId);
        db.WorkflowVersions.Add(version);
        return version;
    }

    /// <summary>Removes the drafts no run names any more (R8.6). Numbered versions are never removed here.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="cancellationToken">Cancels the delete.</param>
    /// <returns>How many drafts went.</returns>
    public static Task<int> PruneDraftsAsync(NeuRailDbContext db, CancellationToken cancellationToken) =>
        db.WorkflowVersions
            .Where(version => version.Number == null && !db.Runs.Any(run => run.WorkflowVersionId == version.Id))
            .ExecuteDeleteAsync(cancellationToken);

    // A stored workflow was validated when it was saved, whatever the size limit was then.
    private static WorkflowDocument? Read(string canonicalJson) =>
        WorkflowSerializer.Read(canonicalJson, new ProjectReadOptions { MaxBytes = int.MaxValue }).Workflow;

    private static WorkflowVersion New(Guid projectId, string workflowId, int? number, string hash, string document, DateTime createdAt, string? createdBy) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        WorkflowId = workflowId,
        Number = number,
        Hash = hash,
        Document = document,
        CreatedAt = createdAt,
        CreatedBy = createdBy,
    };

    private sealed record Latest(int Number, string Hash);
}
