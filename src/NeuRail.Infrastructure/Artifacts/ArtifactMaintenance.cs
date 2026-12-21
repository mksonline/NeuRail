using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Artifacts;

/// <summary>
/// Retention of the artifact workspace (spec §8, DEC-092): a mark-and-sweep after runs moves what nothing keeps to the
/// workspace's <c>trash/</c> and deletes it after the trash days; the quota evicts the least recently used renders first,
/// then sources and packages, never inferences; usage for Settings → Storage; and <i>Clear cache</i> for a project.
/// Kept: pinned artifacts, those any of a widget's last runs used, and anything new or used within the grace period.
/// </summary>
/// <param name="store">The artifact store.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
public sealed class ArtifactMaintenance(FileArtifactStore store, TimeProvider time, ILogger<ArtifactMaintenance> logger)
{
    /// <summary>Runs the clean-up for a workspace; a failure is logged, never thrown, since it runs after a run.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the clean-up.</param>
    /// <returns>What it did, or <see langword="null"/> when it failed.</returns>
    public async Task<SweepResult?> TrySweepAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        try
        {
            return await SweepAsync(workspaceId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ArtifactLog.SweepFailed(logger, exception, workspaceId);
            return null;
        }
    }

    /// <summary>Marks what is kept, moves the rest to the trash, deletes old trash and applies the quota.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the clean-up.</param>
    /// <returns>How many artifacts went to the trash, were deleted and were evicted over the quota.</returns>
    public async Task<SweepResult> SweepAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var options = store.Options;
        var now = time.GetUtcNow().UtcDateTime;
        var grace = now.AddMinutes(-Math.Max(0, options.GraceMinutes));
        await using var db = store.Db(workspaceId);
        var kept = await db.Artifacts.Where(row => row.Status == ArtifactStatus.Kept).ToListAsync(cancellationToken);
        var ids = kept.Select(row => row.Id).ToHashSet();
        var uses = await db.ArtifactUses.AsNoTracking()
            .Where(use => ids.Contains(use.ArtifactId))
            .Select(use => new { use.ArtifactId, use.RunId, use.At })
            .ToListAsync(cancellationToken);

        // Mark: per widget, the runs that used its artifacts, newest first; the last KeepRuns of them keep what they used.
        var byId = kept.ToDictionary(row => row.Id);
        var recent = uses
            .GroupBy(use => NodeKey(byId[use.ArtifactId]))
            .ToDictionary(
                node => node.Key,
                node => node.GroupBy(use => use.RunId).OrderByDescending(run => run.Max(use => use.At)).Take(Math.Max(1, options.KeepRuns)).Select(run => run.Key).ToHashSet(StringComparer.Ordinal));
        var marked = uses.Where(use => recent[NodeKey(byId[use.ArtifactId])].Contains(use.RunId)).Select(use => use.ArtifactId).ToHashSet();
        var unmarked = kept.Where(row => !row.Pinned && row.LastUsedAt < grace && row.CreatedAt < grace && !marked.Contains(row.Id)).ToList();
        foreach (var row in unmarked)
        {
            Trash(workspaceId, row, kept, now);
        }

        // Quota: least recently used first, renders, then sources and packages, files last (links point at them); inferences are never evicted.
        var evicted = 0;
        var used = kept.Where(row => row.Status == ArtifactStatus.Kept).GroupBy(row => row.RelativePath).Sum(group => group.First().Size);
        foreach (var row in kept
            .Where(row => row.Status == ArtifactStatus.Kept && !row.Pinned && row.Folder != ArtifactFolder.Inferences && row.LastUsedAt < grace)
            .OrderBy(row => EvictionOrder(row.Folder)).ThenBy(row => row.LastUsedAt))
        {
            if (used <= options.QuotaBytes)
            {
                break;
            }

            if (Trash(workspaceId, row, kept, now))
            {
                used -= row.Size;
            }

            evicted++;
        }

        // Delete what waited in the trash long enough.
        var expiry = now.AddDays(-Math.Max(0, options.TrashDays));
        var expired = await db.Artifacts.Where(row => row.Status == ArtifactStatus.Trashed && row.TrashedAt < expiry).ToListAsync(cancellationToken);
        foreach (var row in expired)
        {
            var path = store.FullPath(workspaceId, "trash/" + row.RelativePath);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            db.Artifacts.Remove(row);
        }

        await db.SaveChangesAsync(cancellationToken);
        await RewriteIndexesAsync(db, workspaceId, unmarked.Concat(expired), cancellationToken);
        var result = new SweepResult(unmarked.Count + evicted, expired.Count, evicted);
        ArtifactLog.Swept(logger, workspaceId, result.Trashed, result.Deleted, result.Evicted);
        return result;
    }

    /// <summary>The workspace's kept artifacts in bytes by project, widget and kind (Settings → Storage).</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The usage, largest first, with the totals and the quota.</returns>
    public async Task<StorageUsage> UsageAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        var rows = await db.Artifacts.AsNoTracking()
            .Select(row => new { row.ProjectId, row.WorkflowId, row.NodeId, row.Folder, row.Kind, row.Size, row.Status, row.RelativePath })
            .ToListAsync(cancellationToken);
        var names = await db.Projects.AsNoTracking().Select(project => new { project.Id, project.Name }).ToDictionaryAsync(project => project.Id, project => project.Name, cancellationToken);
        var items = rows.Where(row => row.Status == ArtifactStatus.Kept)
            .GroupBy(row => (row.ProjectId, row.WorkflowId, row.NodeId, row.Folder, row.Kind))
            .Select(group => new StorageUsageItem(
                group.Key.ProjectId,
                names.GetValueOrDefault(group.Key.ProjectId, "?"),
                group.Key.WorkflowId,
                group.Key.NodeId,
                WidgetSlug(group.First().RelativePath),
                group.Key.Folder,
                group.Key.Kind,
                group.Count(),
                group.Sum(row => row.Size)))
            .OrderByDescending(item => item.Bytes)
            .ToList();
        return new StorageUsage(
            items,
            rows.Where(row => row.Status == ArtifactStatus.Kept).Sum(row => row.Size),
            rows.Where(row => row.Status == ArtifactStatus.Trashed).Sum(row => row.Size),
            store.Options.QuotaBytes);
    }

    /// <summary>
    /// <i>Clear cache</i> for a project (spec §8): its kept renders, or all its kept artifacts, go to the trash (pinned
    /// ones stay). The next run makes again what it needs.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="projectId">The project, which must be the workspace's.</param>
    /// <param name="rendersOnly">Only renders, or everything.</param>
    /// <param name="cancellationToken">Cancels the clean-up.</param>
    /// <returns>How many artifacts and bytes went, or <see langword="null"/> when the workspace has no such project.</returns>
    public async Task<(int Count, long Bytes)?> ClearAsync(Guid workspaceId, Guid projectId, bool rendersOnly, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        if (!await db.Projects.AnyAsync(project => project.Id == projectId, cancellationToken))
        {
            return null;
        }

        var kept = await db.Artifacts.Where(row => row.Status == ArtifactStatus.Kept).ToListAsync(cancellationToken);
        var cleared = kept.Where(row => row.ProjectId == projectId && !row.Pinned && (!rendersOnly || row.Folder == ArtifactFolder.Renders)).ToList();
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var row in cleared)
        {
            Trash(workspaceId, row, kept, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await RewriteIndexesAsync(db, workspaceId, cleared, cancellationToken);
        return (cleared.Count, cleared.Sum(row => row.Size));
    }

    /// <summary>Pins or unpins one of a project's kept artifacts, so clean-up keeps it (spec §8, §9).</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="pinned">Pin or unpin.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Whether the project has such an artifact.</returns>
    public async Task<bool> PinAsync(Guid workspaceId, Guid projectId, Guid artifactId, bool pinned, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        var row = await db.Artifacts.FirstOrDefaultAsync(row => row.Id == artifactId && row.ProjectId == projectId && row.Status == ArtifactStatus.Kept, cancellationToken);
        if (row is null)
        {
            return false;
        }

        row.Pinned = pinned;
        await db.SaveChangesAsync(cancellationToken);
        await RewriteIndexesAsync(db, workspaceId, [row], cancellationToken);
        return true;
    }

    /// <summary>
    /// Moves one of a project's kept artifacts to the trash (spec §9 Delete): deleted after the trash days, so it can still
    /// be recovered; a step that needs it again makes it again. Pinned or not, the user asked for this one.
    /// </summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>The artifact's size, or <see langword="null"/> when the project has no such kept artifact.</returns>
    public async Task<long?> TrashAsync(Guid workspaceId, Guid projectId, Guid artifactId, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        var row = await db.Artifacts.FirstOrDefaultAsync(row => row.Id == artifactId && row.ProjectId == projectId && row.Status == ArtifactStatus.Kept, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var sharing = await db.Artifacts.Where(other => other.RelativePath == row.RelativePath && other.Status == ArtifactStatus.Kept).ToListAsync(cancellationToken);
        row.Pinned = false;
        Trash(workspaceId, row, sharing, time.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        await RewriteIndexesAsync(db, workspaceId, [row], cancellationToken);
        return row.Size;
    }

    private static (Guid, string, string) NodeKey(ArtifactRecord row) => (row.ProjectId, row.WorkflowId, row.NodeId);

    private static int EvictionOrder(ArtifactFolder folder) => folder switch
    {
        ArtifactFolder.Renders => 0,
        ArtifactFolder.Sources => 1,
        ArtifactFolder.Files => 3,
        _ => 2,
    };

    private static string WidgetSlug(string relativePath)
    {
        var parts = relativePath.Split('/');
        if (parts.Length < 4)
        {
            return "widget";
        }

        var folder = parts[3];
        return folder.LastIndexOf("--", StringComparison.Ordinal) is > 0 and var tag ? folder[..tag] : folder;
    }

    // Moves a row's file to the trash, unless another kept row still uses the same file. Returns whether a file moved.
    private bool Trash(Guid workspaceId, ArtifactRecord row, List<ArtifactRecord> kept, DateTime now)
    {
        row.Status = ArtifactStatus.Trashed;
        row.TrashedAt = now;
        if (kept.Any(other => other.Id != row.Id && other.Status == ArtifactStatus.Kept && other.RelativePath == row.RelativePath))
        {
            return false;
        }

        var from = store.FullPath(workspaceId, row.RelativePath);
        if (!File.Exists(from))
        {
            return false;
        }

        var to = store.FullPath(workspaceId, "trash/" + row.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
        return true;
    }

    private async Task RewriteIndexesAsync(NeuRailDbContext db, Guid workspaceId, IEnumerable<ArtifactRecord> changed, CancellationToken cancellationToken)
    {
        foreach (var node in changed.GroupBy(row => (row.ProjectId, row.WorkflowId, row.NodeId)))
        {
            var parts = node.First().RelativePath.Split('/');
            if (parts.Length > 4)
            {
                await store.WriteIndexAsync(db, workspaceId, node.Key.ProjectId, node.Key.WorkflowId, node.Key.NodeId, string.Join('/', parts[..4]), cancellationToken);
            }
        }
    }
}

/// <summary>What a clean-up did.</summary>
/// <param name="Trashed">Artifacts moved to the trash, eviction included.</param>
/// <param name="Deleted">Artifacts deleted from the trash.</param>
/// <param name="Evicted">Artifacts moved to the trash over the quota.</param>
public sealed record SweepResult(int Trashed, int Deleted, int Evicted);

/// <summary>A workspace's artifact usage (Settings → Storage).</summary>
/// <param name="Items">Bytes by project, widget and kind, largest first.</param>
/// <param name="KeptBytes">The bytes of kept artifacts.</param>
/// <param name="TrashBytes">The bytes waiting in the trash.</param>
/// <param name="QuotaBytes">The workspace's quota.</param>
public sealed record StorageUsage(IReadOnlyList<StorageUsageItem> Items, long KeptBytes, long TrashBytes, long QuotaBytes);

/// <summary>The kept artifacts of one kind made by one widget.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="ProjectName">Its name now.</param>
/// <param name="WorkflowId">The workflow.</param>
/// <param name="NodeId">The widget's id.</param>
/// <param name="Widget">The widget's folder slug.</param>
/// <param name="Folder">The folder.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Count">How many.</param>
/// <param name="Bytes">Their size.</param>
public sealed record StorageUsageItem(Guid ProjectId, string ProjectName, string WorkflowId, string NodeId, string Widget, ArtifactFolder Folder, string Kind, int Count, long Bytes);
