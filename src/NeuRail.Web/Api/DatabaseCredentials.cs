using System.Text.Json;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The workspace's database credentials by name, without their secrets, for the checks that need to know which language a
/// credential's queries are in or which store its file is in (<see cref="DatabaseCredentialKind"/> answers both).
/// </summary>
internal static class DatabaseCredentials
{
    /// <summary>The non-secret values as a credential's values.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The values, with no secrets.</returns>
    public static CredentialValues WithoutSecrets(IReadOnlyDictionary<string, string> settings) => new(settings, CredentialValues.Empty.Secrets);

    /// <summary>Finds database credentials.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="names">The credentials a workflow names; other kinds and unknown names are left out.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Each credential's values without its secrets, by name in any case.</returns>
    public static async Task<Dictionary<string, CredentialValues>> FindAsync(NeuRailDbContext db, IEnumerable<string> names, CancellationToken cancellationToken)
    {
        var wanted = names.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var rows = await db.Credentials.AsNoTracking()
            .Where(row => wanted.Contains(row.Name) && row.Kind == DatabaseCredentialKind.KindId)
            .Select(row => new { row.Name, row.Settings })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            row => row.Name,
            row => WithoutSecrets(JsonSerializer.Deserialize<Dictionary<string, string>>(row.Settings) ?? []),
            StringComparer.OrdinalIgnoreCase);
    }
}
