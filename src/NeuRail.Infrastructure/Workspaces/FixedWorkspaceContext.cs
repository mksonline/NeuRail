namespace NeuRail.Infrastructure.Workspaces;

/// <summary>A workspace context that never changes, for tools, tests and work outside a signed-in request.</summary>
/// <param name="workspaceId">The workspace, or <see langword="null"/> for none.</param>
public sealed class FixedWorkspaceContext(Guid? workspaceId) : IWorkspaceContext
{
    /// <summary>A context without a workspace: workspace-owned queries find nothing.</summary>
    public static FixedWorkspaceContext None { get; } = new(null);

    /// <inheritdoc />
    public Guid? WorkspaceId { get; } = workspaceId;
}
