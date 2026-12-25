using NeuRail.Infrastructure.Workspaces;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The workspace of this scope: in a request, the workspace claim of the signed-in user; in the scope a run worker
/// makes for one run, the workspace of that run's saved request (R8.9). A request can't choose: only the worker sets a
/// <see cref="RunWorkspace"/>, in a scope of its own, and nothing a caller sends reaches it.
/// </summary>
/// <param name="accessor">The current request.</param>
/// <param name="run">The run this scope executes, if a worker made the scope.</param>
internal sealed class HttpWorkspaceContext(IHttpContextAccessor accessor, RunWorkspace run) : IWorkspaceContext
{
    /// <inheritdoc />
    public Guid? WorkspaceId =>
        run.WorkspaceId
        ?? (Guid.TryParse(accessor.HttpContext?.User.FindFirst(WorkspaceClaimsPrincipalFactory.WorkspaceClaim)?.Value, out var id) ? id : null);
}

/// <summary>
/// The workspace of the run a worker's scope executes (R8.9): empty in every request scope. The run worker sets it
/// once, from the saved request, before it resolves anything else in the scope.
/// </summary>
/// <param name="accessor">The current request, which must be none where a run's workspace is set.</param>
internal sealed class RunWorkspace(IHttpContextAccessor accessor)
{
    /// <summary>The run's workspace, or <see langword="null"/> in a scope that runs nothing.</summary>
    public Guid? WorkspaceId { get; private set; }

    /// <summary>Makes this scope the scope of a run in a workspace.</summary>
    /// <param name="workspaceId">The workspace of the run's saved request.</param>
    /// <exception cref="InvalidOperationException">The scope already has a workspace, or belongs to a request.</exception>
    public void Set(Guid workspaceId)
    {
        if (WorkspaceId is not null || accessor.HttpContext is not null)
        {
            throw new InvalidOperationException("Only a run worker's own scope takes a run's workspace, once.");
        }

        WorkspaceId = workspaceId;
    }
}
