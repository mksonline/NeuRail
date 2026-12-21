using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Artifacts;

/// <summary>
/// Reads the artifact catalog for the Artifacts and Decisions views (spec §9, DEC-093): a project's kept artifacts with
/// how runs used them, one artifact's versions and uses, its bytes for a preview, and each widget's latest inferences.
/// Every query runs in a context fixed to the caller's workspace and checks the project is the workspace's.
/// </summary>
/// <param name="store">The file artifact store.</param>
public sealed class ArtifactCatalog(FileArtifactStore store)
{
    /// <summary>The most artifacts one list returns.</summary>
    public const int MaxItems = 500;

    /// <summary>The most runs listed.</summary>
    public const int MaxRuns = 20;

    /// <summary>The most uses and versions an artifact's detail lists.</summary>
    public const int MaxDetailRows = 50;

    /// <summary>The largest inferences artifact the Decisions view reads.</summary>
    public const long MaxDecisionBytes = 4 * 1024 * 1024;

    /// <summary>Lists a project's kept artifacts, newest first, with the runs that used them.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="filter">Which artifacts.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The listing, or <see langword="null"/> when the workspace has no such project.</returns>
    public async Task<ArtifactListing?> ListAsync(Guid workspaceId, Guid projectId, ArtifactFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var db = store.Db(workspaceId);
        if (!await db.Projects.AnyAsync(project => project.Id == projectId, cancellationToken))
        {
            return null;
        }

        var rows = db.Artifacts.AsNoTracking().Where(row => row.ProjectId == projectId && row.Status == ArtifactStatus.Kept);
        if (filter.WorkflowId is { } workflow)
        {
            rows = rows.Where(row => row.WorkflowId == workflow);
        }

        var counts = (await rows.GroupBy(row => row.NodeId).Select(group => new { group.Key, Count = group.Count() }).ToListAsync(cancellationToken))
            .ToDictionary(item => item.Key, item => item.Count, StringComparer.Ordinal);
        if (filter.NodeId is { } node)
        {
            rows = rows.Where(row => row.NodeId == node);
        }

        if (filter.Folder is { } folder)
        {
            rows = rows.Where(row => row.Folder == folder);
        }

        var projectIds = db.Artifacts.Where(row => row.ProjectId == projectId).Select(row => row.Id);
        var runs = await db.ArtifactUses.AsNoTracking()
            .Where(use => projectIds.Contains(use.ArtifactId))
            .GroupBy(use => use.RunId)
            .Select(group => new
            {
                RunId = group.Key,
                At = group.Max(use => use.At),
                Read = group.Count(use => use.Role == "read"),
                Reused = group.Count(use => use.Role == "reused"),
                Produced = group.Count(use => use.Role == "produced"),
            })
            .OrderByDescending(run => run.At)
            .Take(MaxRuns)
            .ToListAsync(cancellationToken);

        List<ArtifactRecord> found;
        Dictionary<Guid, string>? roleInRun = null;
        if (filter.RunId is { } runId)
        {
            var inRun = await db.ArtifactUses.AsNoTracking().Where(use => use.RunId == runId && projectIds.Contains(use.ArtifactId)).ToListAsync(cancellationToken);
            roleInRun = inRun.GroupBy(use => use.ArtifactId).ToDictionary(group => group.Key, group => group.MaxBy(use => Rank(use.Role))!.Role);
            var ids = roleInRun.Keys.ToList();
            found = await rows.Where(row => ids.Contains(row.Id)).OrderByDescending(row => row.CreatedAt).Take(MaxItems).ToListAsync(cancellationToken);
        }
        else
        {
            found = await rows.OrderByDescending(row => row.CreatedAt).Take(MaxItems).ToListAsync(cancellationToken);
        }

        var foundIds = found.Select(row => row.Id).ToList();
        var uses = (await db.ArtifactUses.AsNoTracking().Where(use => foundIds.Contains(use.ArtifactId)).ToListAsync(cancellationToken))
            .GroupBy(use => use.ArtifactId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var items = found.Select(row =>
        {
            var used = uses.GetValueOrDefault(row.Id) ?? [];
            var last = used.MaxBy(use => use.At);
            var role = roleInRun?.GetValueOrDefault(row.Id)
                ?? (last is null ? null : used.Where(use => use.RunId == last.RunId).MaxBy(use => Rank(use.Role))!.Role);
            return new ArtifactItem(FileArtifactStore.ToRef(row), row.WorkflowId, row.NodeId, row.CreatedAt, row.LastUsedAt, row.Pinned)
            {
                Runs = used.Select(use => use.RunId).Distinct(StringComparer.Ordinal).Count(),
                LastRunId = last?.RunId,
                LastRole = role,
            };
        }).ToList();
        return new ArtifactListing(items, [.. runs.Select(run => new ArtifactRun(run.RunId, run.At, run.Read, run.Reused, run.Produced))], counts);
    }

    /// <summary>One artifact of a project with its versions (same widget, folder, kind and subject) and its uses.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The detail, or <see langword="null"/> when the project has no such kept artifact.</returns>
    public async Task<ArtifactDetail?> DetailAsync(Guid workspaceId, Guid projectId, Guid artifactId, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        var row = await db.Artifacts.AsNoTracking().FirstOrDefaultAsync(row => row.Id == artifactId && row.ProjectId == projectId && row.Status == ArtifactStatus.Kept, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var versions = await db.Artifacts.AsNoTracking()
            .Where(other => other.ProjectId == projectId && other.WorkflowId == row.WorkflowId && other.NodeId == row.NodeId && other.Status == ArtifactStatus.Kept
                && other.Folder == row.Folder && other.Kind == row.Kind && other.Subject == row.Subject && other.Qualifier == row.Qualifier)
            .OrderByDescending(other => other.CreatedAt)
            .Take(MaxDetailRows)
            .ToListAsync(cancellationToken);
        var uses = await db.ArtifactUses.AsNoTracking()
            .Where(use => use.ArtifactId == artifactId)
            .OrderByDescending(use => use.At)
            .Take(MaxDetailRows)
            .ToListAsync(cancellationToken);
        var item = new ArtifactItem(FileArtifactStore.ToRef(row), row.WorkflowId, row.NodeId, row.CreatedAt, row.LastUsedAt, row.Pinned)
        {
            Runs = uses.Select(use => use.RunId).Distinct(StringComparer.Ordinal).Count(),
            LastRunId = uses.FirstOrDefault()?.RunId,
            LastRole = uses.FirstOrDefault()?.Role,
        };
        return new ArtifactDetail(
            item,
            row.ProducerVersion,
            row.OpKey,
            [.. versions.Select(version => new ArtifactItem(FileArtifactStore.ToRef(version), version.WorkflowId, version.NodeId, version.CreatedAt, version.LastUsedAt, version.Pinned))],
            [.. uses.Select(use => new ArtifactUseEntry(use.RunId, use.StepId, use.ArtifactId, use.Role, new DateTimeOffset(DateTime.SpecifyKind(use.At, DateTimeKind.Utc)), use.CallPath))]);
    }

    /// <summary>Opens a project's kept artifact for a preview.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="artifactId">The artifact.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The artifact and its bytes (the caller disposes the stream), or <see langword="null"/> when there is no such artifact or its file is gone.</returns>
    public async Task<(ArtifactRef Artifact, Stream Content)?> OpenAsync(Guid workspaceId, Guid projectId, Guid artifactId, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        var row = await db.Artifacts.AsNoTracking().FirstOrDefaultAsync(row => row.Id == artifactId && row.ProjectId == projectId && row.Status == ArtifactStatus.Kept, cancellationToken);
        if (row is null)
        {
            return null;
        }

        try
        {
            return (FileArtifactStore.ToRef(row), store.Open(workspaceId, row.RelativePath));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Each widget's latest inferences in a workflow (spec §9 Decisions): the <c>decisions</c> artifacts its most recent
    /// run used, read back; artifacts never used by a run count by their newest version per subject.
    /// </summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The inferences by widget, or <see langword="null"/> when the workspace has no such project.</returns>
    public async Task<IReadOnlyList<NodeDecisions>?> DecisionsAsync(Guid workspaceId, Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        await using var db = store.Db(workspaceId);
        if (!await db.Projects.AnyAsync(project => project.Id == projectId, cancellationToken))
        {
            return null;
        }

        var rows = await db.Artifacts.AsNoTracking()
            .Where(row => row.ProjectId == projectId && row.WorkflowId == workflowId && row.Status == ArtifactStatus.Kept
                && row.Folder == ArtifactFolder.Inferences && row.Kind == Inferences.Kind)
            .ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var uses = await db.ArtifactUses.AsNoTracking().Where(use => ids.Contains(use.ArtifactId)).ToListAsync(cancellationToken);
        var result = new List<NodeDecisions>();
        foreach (var node in rows.GroupBy(row => row.NodeId).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var nodeIds = node.Select(row => row.Id).ToHashSet();
            var latest = uses.Where(use => nodeIds.Contains(use.ArtifactId)).MaxBy(use => use.At);
            var chosen = latest is null
                ? node.GroupBy(row => row.Subject).Select(group => group.MaxBy(row => row.CreatedAt)!).ToList()
                : [.. node.Where(row => uses.Any(use => use.RunId == latest.RunId && use.ArtifactId == row.Id))];
            var read = new List<(ArtifactRef, IReadOnlyList<Inference>)>();
            foreach (var row in chosen.Where(row => row.Size <= MaxDecisionBytes).OrderBy(row => row.Subject, StringComparer.Ordinal))
            {
                if (await ReadJsonAsync(workspaceId, row.RelativePath, cancellationToken) is { } content)
                {
                    read.Add((FileArtifactStore.ToRef(row), Inferences.Read(content)));
                }
            }

            result.Add(new NodeDecisions(node.Key, latest?.RunId, latest is null ? null : new DateTimeOffset(DateTime.SpecifyKind(latest.At, DateTimeKind.Utc)), read));
        }

        return result;
    }

    private async Task<JsonNode?> ReadJsonAsync(Guid workspaceId, string relativePath, CancellationToken cancellationToken)
    {
        try
        {
            var stream = store.Open(workspaceId, relativePath);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonNode.ParseAsync(stream, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }, cancellationToken: cancellationToken);
            }
        }
        catch (Exception exception) when (exception is JsonException or FileNotFoundException or IOException)
        {
            return null;
        }
    }

    private static int Rank(string role) => role switch
    {
        "produced" => 2,
        "reused" => 1,
        _ => 0,
    };
}

/// <summary>Which of a project's artifacts to list; empty members match all.</summary>
public sealed record ArtifactFilter
{
    /// <summary>Only this workflow's.</summary>
    public string? WorkflowId { get; init; }

    /// <summary>Only this widget's.</summary>
    public string? NodeId { get; init; }

    /// <summary>Only those this run used.</summary>
    public string? RunId { get; init; }

    /// <summary>Only this folder.</summary>
    public ArtifactFolder? Folder { get; init; }
}

/// <summary>A project's artifacts, the runs that used them and the count per widget.</summary>
/// <param name="Items">The artifacts, newest first.</param>
/// <param name="Runs">The latest runs that used the project's artifacts, newest first.</param>
/// <param name="Counts">Kept artifacts per widget id.</param>
public sealed record ArtifactListing(IReadOnlyList<ArtifactItem> Items, IReadOnlyList<ArtifactRun> Runs, IReadOnlyDictionary<string, int> Counts);

/// <summary>A kept artifact with how it was used.</summary>
/// <param name="Artifact">The artifact.</param>
/// <param name="WorkflowId">Its workflow.</param>
/// <param name="NodeId">The widget that made it.</param>
/// <param name="CreatedAt">When it was made (UTC).</param>
/// <param name="LastUsedAt">When a step last used it (UTC).</param>
/// <param name="Pinned">Whether a user pinned it.</param>
public sealed record ArtifactItem(ArtifactRef Artifact, string WorkflowId, string NodeId, DateTime CreatedAt, DateTime LastUsedAt, bool Pinned)
{
    /// <summary>How many runs used it.</summary>
    public int Runs { get; init; }

    /// <summary>The latest run that used it (or the listed run).</summary>
    public string? LastRunId { get; init; }

    /// <summary>How that run used it: <c>read</c>, <c>reused</c> or <c>produced</c>.</summary>
    public string? LastRole { get; init; }
}

/// <summary>A run that used a project's artifacts.</summary>
/// <param name="RunId">The run.</param>
/// <param name="At">Its latest use (UTC).</param>
/// <param name="Read">Artifacts read.</param>
/// <param name="Reused">Artifacts reused.</param>
/// <param name="Produced">Artifacts made.</param>
public sealed record ArtifactRun(string RunId, DateTime At, int Read, int Reused, int Produced);

/// <summary>An artifact with its versions and uses.</summary>
/// <param name="Item">The artifact.</param>
/// <param name="Producer">The widget type and version that made it.</param>
/// <param name="OperationKey">The key it was kept under, if any.</param>
/// <param name="Versions">The versions with the same widget, folder, kind and subject, newest first (it included).</param>
/// <param name="Uses">Its latest uses, newest first.</param>
public sealed record ArtifactDetail(ArtifactItem Item, string Producer, string? OperationKey, IReadOnlyList<ArtifactItem> Versions, IReadOnlyList<ArtifactUseEntry> Uses);

/// <summary>One widget's latest inferences.</summary>
/// <param name="NodeId">The widget.</param>
/// <param name="RunId">The run they come from, when known.</param>
/// <param name="At">When that run used them.</param>
/// <param name="Artifacts">Each inferences artifact with what it holds.</param>
public sealed record NodeDecisions(string NodeId, string? RunId, DateTimeOffset? At, IReadOnlyList<(ArtifactRef Artifact, IReadOnlyList<Inference> Inferences)> Artifacts);
