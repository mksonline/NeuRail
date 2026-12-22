using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The names shown for who updated a project or started a run (R4.11). Rows keep user ids (Q8); the name is read when a
/// list is served, and only for users of the caller's own workspace: an id from anywhere else stays unknown.
/// </summary>
internal static class UserNames
{
    /// <summary>The user names of the given ids, for users of the current workspace.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="userIds">The ids on the rows; <see langword="null"/> ones are skipped.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>User name by user id; an id with no user in this workspace is left out.</returns>
    public static async Task<IReadOnlyDictionary<string, string>> OfAsync(NeuRailDbContext db, IEnumerable<string?> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0 || db.CurrentWorkspaceId is not { } workspaceId)
        {
            return new Dictionary<string, string>();
        }

        return await db.Users.AsNoTracking()
            .Where(user => user.WorkspaceId == workspaceId && ids.Contains(user.Id) && user.UserName != null)
            .ToDictionaryAsync(user => user.Id, user => user.UserName!, StringComparer.Ordinal, cancellationToken);
    }
}
