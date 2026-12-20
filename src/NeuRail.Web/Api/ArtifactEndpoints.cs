using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>
/// The artifact workspace's storage (DEC-092, spec §8): <c>GET /api/v1/storage</c> lists the caller's workspace's usage
/// by project, widget and kind; <c>POST /api/v1/projects/{id}/artifacts/clear</c> is <i>Clear cache</i> for a project
/// (renders only, or everything), audited. Authenticated, antiforgery-checked and scoped to the caller's workspace:
/// another workspace's project is 404 and its usage is never listed.
/// </summary>
internal static class ArtifactEndpoints
{
    /// <summary>Maps the endpoints.</summary>
    /// <param name="api">The API group.</param>
    public static void MapArtifactEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/storage", UsageAsync);
        api.MapPost("/projects/{id:guid}/artifacts/clear", ClearAsync);
    }

    private static async Task<Ok<StorageUsageDto>> UsageAsync(NeuRailDbContext db, ArtifactMaintenance maintenance, CancellationToken cancellationToken)
    {
        var usage = await maintenance.UsageAsync(db.CurrentWorkspaceId!.Value, cancellationToken);
        return TypedResults.Ok(new StorageUsageDto(
            [.. usage.Items.Select(item => new StorageUsageItemDto(
                item.ProjectId, item.ProjectName, item.WorkflowId, item.NodeId, item.Widget, ArtifactNames.FolderName(item.Folder), item.Kind, item.Count, item.Bytes))],
            usage.KeptBytes,
            usage.TrashBytes,
            usage.QuotaBytes));
    }

    private static async Task<Results<NotFound, Ok<ArtifactsClearedDto>>> ClearAsync(
        Guid id, ArtifactClearDto input, HttpContext context, NeuRailDbContext db, ArtifactMaintenance maintenance, AuditLog audit, CancellationToken cancellationToken)
    {
        var workspace = db.CurrentWorkspaceId!.Value;
        if (await maintenance.ClearAsync(workspace, id, input.RendersOnly, cancellationToken) is not { } cleared)
        {
            return TypedResults.NotFound();
        }

        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(
            new AuditEntry(AuditEventTypes.ArtifactsCleared, actor.UserId, workspace, $"{id:N} {(input.RendersOnly ? "renders" : "all")}: {cleared.Count}", actor.IpAddress),
            cancellationToken);
        return TypedResults.Ok(new ArtifactsClearedDto(cleared.Count, cleared.Bytes));
    }
}
