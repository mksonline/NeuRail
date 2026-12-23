using NeuRail.Core.Artifacts;
using NeuRail.Engine;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Descriptions;

namespace NeuRail.Web.Artifacts;

/// <summary>
/// Plugs Infrastructure's artifact store, fingerprints and source descriptions into the Engine's
/// <see cref="IArtifactWorkspace"/>, <see cref="ISourceFingerprints"/> and <see cref="ISourceTags"/> (DEC-092, DEC-132): Infrastructure doesn't reference the Engine, so the host maps the types.
/// Ids that aren't GUIDs find nothing.
/// </summary>
/// <param name="store">The file artifact store.</param>
/// <param name="fingerprints">The source fingerprints.</param>
/// <param name="descriptions">The source descriptions, which hold the tags.</param>
internal sealed class ArtifactWorkspaceAdapter(FileArtifactStore store, SourceFingerprints fingerprints, SourceDescriptionStore descriptions)
    : IArtifactWorkspace, ISourceFingerprints, ISourceTags
{
    /// <inheritdoc />
    public Task<ArtifactRef?> FindAsync(ArtifactScope scope, string operationKey, CancellationToken cancellationToken) =>
        Location(scope) is { } at ? store.FindAsync(at, operationKey, cancellationToken) : Task.FromResult<ArtifactRef?>(null);

    /// <inheritdoc />
    public Task<ArtifactRef?> PutAsync(ArtifactScope scope, ArtifactDraft draft, string? operationKey, CancellationToken cancellationToken) =>
        Location(scope) is { } at ? store.PutAsync(at, draft, operationKey, cancellationToken) : Task.FromResult<ArtifactRef?>(null);

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(ArtifactScope scope, ArtifactRef artifact, CancellationToken cancellationToken) =>
        Location(scope) is { } at ? store.OpenReadAsync(at, artifact, cancellationToken) : throw new FileNotFoundException("This widget has no such artifact.");

    /// <inheritdoc />
    public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactScope scope, ArtifactQuery query, CancellationToken cancellationToken) =>
        Location(scope) is { } at ? store.ListAsync(at, query, cancellationToken) : Task.FromResult<IReadOnlyList<ArtifactRef>>([]);

    /// <inheritdoc />
    public Task RecordUsesAsync(string workspaceId, IReadOnlyList<ArtifactUse> uses, CancellationToken cancellationToken) =>
        Guid.TryParse(workspaceId, out var workspace)
            ? store.RecordUsesAsync(
                workspace,
                [.. uses.Where(use => Guid.TryParse(use.ArtifactId, out _)).Select(use => new ArtifactUseEntry(
                    use.RunId, use.StepId, Guid.Parse(use.ArtifactId), Role(use.Role), use.At, use.CallPath))],
                cancellationToken)
            : Task.CompletedTask;

    /// <inheritdoc />
    public Task<string?> FindAsync(string workspaceId, SourceFile file, CancellationToken cancellationToken) =>
        Guid.TryParse(workspaceId, out var workspace)
            ? fingerprints.FindAsync(workspace, file.Store, file.Path, file.Size, file.Modified, file.ETag, cancellationToken)
            : Task.FromResult<string?>(null);

    /// <inheritdoc />
    public Task SaveAsync(string workspaceId, SourceFile file, string sha256, CancellationToken cancellationToken) =>
        Guid.TryParse(workspaceId, out var workspace)
            ? fingerprints.SaveAsync(workspace, file.Store, file.Path, file.Size, file.Modified, file.ETag, sha256, cancellationToken)
            : Task.CompletedTask;

    /// <inheritdoc />
    public Task<string> StampAsync(string workspaceId, string store, string path, CancellationToken cancellationToken) =>
        Guid.TryParse(workspaceId, out var workspace) ? descriptions.StampAsync(workspace, store, path, cancellationToken) : Task.FromResult(string.Empty);

    private static ArtifactLocation? Location(ArtifactScope scope) =>
        Guid.TryParse(scope.WorkspaceId, out var workspace) && Guid.TryParse(scope.Project.Id, out var project)
            ? new ArtifactLocation(workspace, project, scope.Project.Name, scope.Project.WorkflowId, scope.NodeId, scope.NodeLabel, scope.WidgetType, scope.WidgetVersion, scope.DefinitionHash)
            : null;

    private static string Role(ArtifactRole role) => role switch
    {
        ArtifactRole.Produced => "produced",
        ArtifactRole.Reused => "reused",
        _ => "read",
    };
}
