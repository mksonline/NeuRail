using System.Security.Claims;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// The workspace of a scope (R8.9): a request's comes from its signed-in user and nothing else; a run worker's scope
/// takes its run's, once, and no request's scope can.
/// </summary>
public sealed class RunWorkspaceTests
{
    private static readonly Guid Mine = Guid.NewGuid();
    private static readonly Guid Theirs = Guid.NewGuid();

    [Fact]
    public void WorkspaceId_InARequest_IsTheSignedInUsersClaim()
    {
        var accessor = Request(Mine);

        var context = new HttpWorkspaceContext(accessor, new RunWorkspace(accessor));

        Assert.Equal(Mine, context.WorkspaceId);
    }

    [Fact]
    public void WorkspaceId_InAWorkersScope_IsTheRunsWorkspace()
    {
        var accessor = new HttpContextAccessor();
        var run = new RunWorkspace(accessor);
        var context = new HttpWorkspaceContext(accessor, run);
        var before = context.WorkspaceId;

        run.Set(Theirs);

        Assert.Null(before);
        Assert.Equal(Theirs, context.WorkspaceId);
    }

    [Fact]
    public void Set_InARequest_ThrowsAndTheRequestKeepsItsOwnWorkspace()
    {
        // No request can make its scope a run's scope, whatever it sends.
        var accessor = Request(Mine);
        var run = new RunWorkspace(accessor);

        Assert.Throws<InvalidOperationException>(() => run.Set(Theirs));

        Assert.Equal(Mine, new HttpWorkspaceContext(accessor, run).WorkspaceId);
    }

    [Fact]
    public void Set_Twice_Throws()
    {
        var run = new RunWorkspace(new HttpContextAccessor());
        run.Set(Mine);

        Assert.Throws<InvalidOperationException>(() => run.Set(Theirs));

        Assert.Equal(Mine, run.WorkspaceId);
    }

    private static HttpContextAccessor Request(Guid workspaceId) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(WorkspaceClaimsPrincipalFactory.WorkspaceClaim, workspaceId.ToString())], "test")),
        },
    };
}
