namespace NeuRail.Infrastructure.Workspaces;

/// <summary>
/// The workspace the current request works in. The database scopes every workspace-owned query to it, so another
/// workspace's rows are never found (<c>docs/SECURITY.md</c>, workspace isolation).
/// </summary>
public interface IWorkspaceContext
{
    /// <summary>The current workspace, or <see langword="null"/> when there is none (for example before sign-in).</summary>
    Guid? WorkspaceId { get; }
}
