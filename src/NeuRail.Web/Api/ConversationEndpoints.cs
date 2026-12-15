using System.Globalization;
using System.Security.Claims;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Remembered chats (R2.7, P12): <c>/api/v1/conversations</c> lists, shows and deletes the signed-in user's own
/// conversations, one at a time or all together. Another user's conversation is a 404, as is another workspace's.
/// </summary>
internal static class ConversationEndpoints
{
    /// <summary>Maps the remembered chat endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapConversationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/conversations", ListAsync);
        api.MapGet("/conversations/{id:guid}", GetAsync);
        api.MapDelete("/conversations/{id:guid}", DeleteAsync);
        api.MapDelete("/conversations", DeleteAllAsync);
    }

    // The newest first; projectId narrows the list to one project, for the Chat tab to reopen its latest chat.
    private static async Task<Ok<List<ConversationSummaryDto>>> ListAsync(
        Guid? projectId, ClaimsPrincipal user, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var userId = UserId(user);
        var query = db.Conversations.AsNoTracking().Where(row => row.UserId == userId);
        if (projectId is { } project)
        {
            query = query.Where(row => row.ProjectId == project);
        }

        var list = await query
            .Join(db.Projects, row => row.ProjectId, project => project.Id, (row, project) => new { row, project.Name })
            .OrderByDescending(pair => pair.row.UpdatedAt)
            .Select(pair => new ConversationSummaryDto(pair.row.Id, pair.row.ProjectId, pair.Name, pair.row.Title, pair.row.TurnCount, pair.row.UpdatedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(list);
    }

    private static async Task<Results<NotFound, Ok<ConversationDto>>> GetAsync(
        Guid id, ClaimsPrincipal user, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var userId = UserId(user);
        var row = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.UserId == userId, cancellationToken);
        return row is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new ConversationDto(row.Id, row.ProjectId, row.Title, ChatMemory.ReadTurns(row.Turns)));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var userId = UserId(context.User);
        var row = await db.Conversations.FirstOrDefaultAsync(row => row.Id == id && row.UserId == userId, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        db.Conversations.Remove(row);
        await AuditAsync(AuditEventTypes.ConversationDeleted, row.Title, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAllAsync(HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var userId = UserId(context.User);
        var deleted = await db.Conversations.Where(row => row.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await AuditAsync(AuditEventTypes.ConversationsDeleted, deleted.ToString(CultureInfo.InvariantCulture), context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The audit log saves the pending change with its entry.
    private static Task AuditAsync(string type, string subject, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject, actor.IpAddress), cancellationToken);
    }

    // The API's fallback policy has signed the caller in, so the id is there.
    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
