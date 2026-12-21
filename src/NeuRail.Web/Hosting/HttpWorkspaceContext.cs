using NeuRail.Infrastructure.Workspaces;

namespace NeuRail.Web.Hosting;

/// <summary>The workspace of the signed-in user, read from the workspace claim of the request.</summary>
/// <param name="accessor">The current request.</param>
internal sealed class HttpWorkspaceContext(IHttpContextAccessor accessor) : IWorkspaceContext
{
    /// <inheritdoc />
    public Guid? WorkspaceId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(WorkspaceClaimsPrincipalFactory.WorkspaceClaim)?.Value, out var id) ? id : null;
}
