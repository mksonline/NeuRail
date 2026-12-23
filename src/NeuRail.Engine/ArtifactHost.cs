using NeuRail.Core.Artifacts;

namespace NeuRail.Engine;

/// <summary>
/// Where a run's workflow lives (DEC-092), so its widgets' artifacts go to the right folders: the project's id and name
/// and the workflow's id. Hosts that set none (<see cref="RunOptions.Project"/>) run without artifacts.
/// </summary>
/// <param name="Id">The project's id.</param>
/// <param name="Name">The project's name, for the folder's cosmetic slug.</param>
/// <param name="WorkflowId">The workflow's id within the project.</param>
public sealed record RunProject(string Id, string Name, string WorkflowId);

/// <summary>
/// The widget node that defines a piece of work (spec §1 principle 7, DEC-092): its artifacts are stored in its folder,
/// whichever run or caller used them.
/// </summary>
/// <param name="WorkspaceId">The workspace; every lookup is checked against it.</param>
/// <param name="Project">The project and workflow.</param>
/// <param name="NodeId">The widget's id in the workflow.</param>
/// <param name="NodeLabel">The widget's label, for the folder's cosmetic slug.</param>
/// <param name="WidgetType">The widget's type id.</param>
/// <param name="WidgetVersion">The widget's version.</param>
/// <param name="DefinitionHash">The hash of the widget's type, version and filled properties.</param>
public sealed record ArtifactScope(
    string WorkspaceId, RunProject Project, string NodeId, string NodeLabel, string WidgetType, int WidgetVersion, string DefinitionHash);

/// <summary>How a step used an artifact (spec §6 <c>ArtifactUses.Role</c>).</summary>
public enum ArtifactRole
{
    /// <summary>The step opened an artifact it didn't look up by key.</summary>
    Read,

    /// <summary>The step found the artifact by its key instead of doing the work again, or was reused from the step cache.</summary>
    Reused,

    /// <summary>The step made the artifact.</summary>
    Produced,
}

/// <summary>One use of an artifact by a step (spec §6, lineage).</summary>
/// <param name="RunId">The run.</param>
/// <param name="StepId">The widget's id, with the frame item when inside a frame.</param>
/// <param name="ArtifactId">The artifact's catalog id.</param>
/// <param name="Role">How it was used.</param>
/// <param name="At">When.</param>
public sealed record ArtifactUse(string RunId, string StepId, string ArtifactId, ArtifactRole Role, DateTimeOffset At)
{
    /// <summary>Where the step ran from, for reused projects (spec §13); empty for a run of the project itself.</summary>
    public string CallPath { get; init; } = string.Empty;
}

/// <summary>
/// The host's artifact workspace (DEC-092): the catalog and the files behind each step's <see cref="IArtifactStore"/>.
/// Every member checks <see cref="ArtifactScope.WorkspaceId"/>; a scope only reaches its own node's artifacts.
/// </summary>
public interface IArtifactWorkspace
{
    /// <summary>Finds the node's artifact kept under an operation key.</summary>
    /// <param name="scope">The node.</param>
    /// <param name="operationKey">The operation key: the widget's key with the producer and its definition.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The artifact, or <see langword="null"/>.</returns>
    Task<ArtifactRef?> FindAsync(ArtifactScope scope, string operationKey, CancellationToken cancellationToken);

    /// <summary>Keeps an artifact in the node's folder, or declines (a secret pattern, a size cap).</summary>
    /// <param name="scope">The node.</param>
    /// <param name="draft">The artifact.</param>
    /// <param name="operationKey">Its operation key, or <see langword="null"/> for a record of the run only.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The kept artifact, or <see langword="null"/> when declined.</returns>
    Task<ArtifactRef?> PutAsync(ArtifactScope scope, ArtifactDraft draft, string? operationKey, CancellationToken cancellationToken);

    /// <summary>Opens one of the node's artifacts.</summary>
    /// <param name="scope">The node.</param>
    /// <param name="artifact">The artifact.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="FileNotFoundException">The node has no such artifact, or its file is gone.</exception>
    Task<Stream> OpenReadAsync(ArtifactScope scope, ArtifactRef artifact, CancellationToken cancellationToken);

    /// <summary>Lists the node's artifacts, newest first.</summary>
    /// <param name="scope">The node.</param>
    /// <param name="query">Which ones.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The artifacts.</returns>
    Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactScope scope, ArtifactQuery query, CancellationToken cancellationToken);

    /// <summary>Records what a step used (lineage and retention).</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="uses">The uses.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when they are recorded.</returns>
    Task RecordUsesAsync(string workspaceId, IReadOnlyList<ArtifactUse> uses, CancellationToken cancellationToken);
}

/// <summary>
/// Source fingerprints kept across sessions (spec §4, DEC-092): a file's SHA-256 by its store, path, size, last-write time
/// and version tag, so an unchanged file isn't read again to check it.
/// </summary>
public interface ISourceFingerprints
{
    /// <summary>The SHA-256 recorded for a file, when its size, time and tag are what they were.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="file">The file as the store lists it now.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The hash, or <see langword="null"/> when none matches (or the store gives no time or tag).</returns>
    Task<string?> FindAsync(string workspaceId, SourceFile file, CancellationToken cancellationToken);

    /// <summary>Records a file's SHA-256 with its size, time and tag.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="file">The file.</param>
    /// <param name="sha256">Its hash.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when it is recorded.</returns>
    Task SaveAsync(string workspaceId, SourceFile file, string sha256, CancellationToken cancellationToken);
}

/// <summary>
/// What the host knows by itself of a source file's sensitive columns (DEC-132): a tag that another run found masks more
/// of the file than a kept result shows, so a step that read the file is reused only while the tags are the same.
/// </summary>
public interface ISourceTags
{
    /// <summary>A text that changes when a tag of a file is added.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path in it.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The stamp; empty when the file has no tag.</returns>
    Task<string> StampAsync(string workspaceId, string store, string path, CancellationToken cancellationToken);
}

/// <summary>A file in a document store as its listing describes it.</summary>
/// <param name="Store">The store's name.</param>
/// <param name="Path">The path inside the store.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Modified">When it last changed, when known.</param>
/// <param name="ETag">Its version tag, when the store has one.</param>
public sealed record SourceFile(string Store, string Path, long Size, DateTimeOffset? Modified, string? ETag);
