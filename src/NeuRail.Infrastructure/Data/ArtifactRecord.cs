using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.Infrastructure.Data;

/// <summary>
/// One kept artifact in the catalog (spec §6, DEC-092): a file in the artifact area, found by its node, its operation key
/// and its content hash. The file is named after its content and never changes; <see cref="RelativePath"/> is built from
/// ids and slugs only.
/// </summary>
public sealed class ArtifactRecord : IWorkspaceOwned
{
    /// <summary>The longest widget, workflow or node id (<c>Identifiers</c>).</summary>
    public const int MaxIdLength = 64;

    /// <summary>The longest path inside the artifact area.</summary>
    public const int MaxPathLength = 400;

    /// <summary>Gets or sets the artifact's id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the project that defines the work.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Gets or sets the workflow within the project.</summary>
    public required string WorkflowId { get; set; }

    /// <summary>Gets or sets the widget node that made it.</summary>
    public required string NodeId { get; set; }

    /// <summary>Gets or sets the hash of the node's type, version and filled properties when it was made.</summary>
    public required string DefinitionHash { get; set; }

    /// <summary>Gets or sets its folder.</summary>
    public ArtifactFolder Folder { get; set; }

    /// <summary>Gets or sets its kind.</summary>
    public required string Kind { get; set; }

    /// <summary>Gets or sets its subject.</summary>
    public required string Subject { get; set; }

    /// <summary>Gets or sets its variant, if any.</summary>
    public string? Qualifier { get; set; }

    /// <summary>Gets or sets the SHA-256 of its bytes.</summary>
    public required string Hash { get; set; }

    /// <summary>Gets or sets the operation key it was kept under, or <see langword="null"/> for a record of a run only.</summary>
    public string? OpKey { get; set; }

    /// <summary>Gets or sets its file, relative to the workspace's artifact folder, <c>/</c>-separated.</summary>
    public required string RelativePath { get; set; }

    /// <summary>Gets or sets its size in bytes.</summary>
    public long Size { get; set; }

    /// <summary>Gets or sets its media type.</summary>
    public required string MediaType { get; set; }

    /// <summary>Gets or sets the highest sensitivity of what it was made from, when known.</summary>
    public Sensitivity? Sensitivity { get; set; }

    /// <summary>Gets or sets whether it is kept or waits in the trash.</summary>
    public ArtifactStatus Status { get; set; }

    /// <summary>Gets or sets the widget type and version that made it, as <c>type@version</c>.</summary>
    public required string ProducerVersion { get; set; }

    /// <summary>Gets or sets when it was made (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Gets or sets when a step last used it (UTC).</summary>
    public DateTime LastUsedAt { get; set; }

    /// <summary>Gets or sets when it went to the trash (UTC).</summary>
    public DateTime? TrashedAt { get; set; }

    /// <summary>Gets or sets whether a user pinned it, so clean-up keeps it.</summary>
    public bool Pinned { get; set; }
}

/// <summary>Where a catalogued artifact is.</summary>
public enum ArtifactStatus
{
    /// <summary>Kept in its widget's folder.</summary>
    Kept,

    /// <summary>In the workspace's trash, deleted after the trash days (spec §8).</summary>
    Trashed,
}

/// <summary>One use of an artifact by a step (spec §6, lineage).</summary>
public sealed class ArtifactUseRecord : IWorkspaceOwned
{
    /// <summary>Gets or sets the row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the run that started it all (the caller's run, for a reused project).</summary>
    public required string RootRunId { get; set; }

    /// <summary>Gets or sets the run.</summary>
    public required string RunId { get; set; }

    /// <summary>Gets or sets where the step ran from (spec §13); empty for a project's own run.</summary>
    public required string CallPath { get; set; }

    /// <summary>Gets or sets the step: the widget's id, with the frame item inside a frame.</summary>
    public required string StepId { get; set; }

    /// <summary>Gets or sets the artifact.</summary>
    public Guid ArtifactId { get; set; }

    /// <summary>Gets or sets how the step used it: <c>read</c>, <c>reused</c> or <c>produced</c>.</summary>
    public required string Role { get; set; }

    /// <summary>Gets or sets when (UTC).</summary>
    public DateTime At { get; set; }
}

/// <summary>A source file's fingerprint (spec §4, §6): its SHA-256 by store, path, size, time and tag.</summary>
public sealed class FingerprintRecord : IWorkspaceOwned
{
    /// <summary>The longest path kept.</summary>
    public const int MaxPathLength = 1024;

    /// <summary>Gets or sets the row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the store's name.</summary>
    public required string Store { get; set; }

    /// <summary>Gets or sets the file's path inside the store.</summary>
    public required string Path { get; set; }

    /// <summary>Gets or sets its size in bytes.</summary>
    public long Size { get; set; }

    /// <summary>Gets or sets when it last changed (UTC), when the store knows.</summary>
    public DateTime? LastWriteUtc { get; set; }

    /// <summary>Gets or sets its version tag, when the store has one.</summary>
    public string? ETag { get; set; }

    /// <summary>Gets or sets its SHA-256.</summary>
    public required string Sha256 { get; set; }

    /// <summary>Gets or sets when it was hashed (UTC).</summary>
    public DateTime CheckedAt { get; set; }
}
