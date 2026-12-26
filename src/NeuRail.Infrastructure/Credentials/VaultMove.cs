using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.References;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Moves the rows of before the vault to where they belong since it (DEC-162, DEC-171, R10.4), once, at start-up. A
/// credential that was a connection to a model (Ollama, OpenAI-compatible, Claude, Echo) becomes:
/// <list type="bullet">
/// <item>an <b>assistant of the same name</b>, with its provider and address, so a widget or a store that names the
/// connection finds it as before;</item>
/// <item>a <b>credential of the vault</b> with its key, bound to the host of that address, so the key goes nowhere else;</item>
/// <item>the provider and address of <b>every assistant that talked through it</b>.</item>
/// </list>
/// A database credential stays where it is, whole. Each workspace moves in one transaction, and a credential's row is
/// deleted only after what replaces it is written. A credential whose secret this server can't read stays as it is, to
/// be moved when it can be read or deleted by its owner. Nothing here logs or returns a secret.
/// <para>
/// When an assistant already has a connection's name and talks through another one, neither keeps the name (Q3): a
/// workflow that names either then finds no assistant, and never the other provider.
/// </para>
/// </summary>
/// <param name="options">The database, to open it for each workspace in turn.</param>
/// <param name="kinds">The providers, to tell a model's connection from a database's.</param>
/// <param name="credentials">Decrypts the secrets as they were stored.</param>
/// <param name="vault">Encrypts them for the vault.</param>
/// <param name="timeProvider">The clock, for the audit entry.</param>
/// <param name="logger">Says what moved, by count.</param>
public sealed partial class VaultMove(
    DbContextOptions<NeuRailDbContext> options, CredentialKindRegistry kinds, CredentialVault credentials, ApiKeyVault vault, TimeProvider timeProvider,
    ILogger<VaultMove> logger)
{
    /// <summary>The audit event of a workspace whose connections moved.</summary>
    public const string AuditEventType = "credential.moved-to-vault";

    /// <summary>What a connection's name gets when an assistant has it already and talks through another one.</summary>
    public const string ConnectionSuffix = " (connection)";

    /// <summary>What such an assistant's name gets.</summary>
    public const string AssistantSuffix = " (assistant)";

    /// <summary>Moves every workspace's connections. It does nothing where there is nothing left to move.</summary>
    /// <param name="cancellationToken">Cancels the move; a workspace is moved whole or not at all.</param>
    /// <returns>How many connections moved.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var providers = kinds.Kinds.Where(kind => kind.IsAssistant).Select(kind => kind.Id).ToList();
        List<Guid> workspaces;
        await using (var all = new NeuRailDbContext(options, new FixedWorkspaceContext(null)))
        {
            workspaces = await all.Credentials.IgnoreQueryFilters().AsNoTracking()
                .Where(row => providers.Contains(row.Kind))
                .Select(row => row.WorkspaceId)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var moved = 0;
        foreach (var workspace in workspaces)
        {
            await using var db = new NeuRailDbContext(options, new FixedWorkspaceContext(workspace));
            try
            {
                moved += await MoveAsync(db, providers, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is DbUpdateException or JsonException or InvalidOperationException or ArgumentException or FormatException)
            {
                // One workspace's rows must not stop the server for the others: its move is undone whole, its
                // connections stay as they were (no assistant is made of them), and the next start tries again.
                LogFailed(logger, workspace, exception.GetType().Name);
            }
        }

        if (moved > 0)
        {
            LogMoved(logger, moved, workspaces.Count);
        }

        return moved;
    }

    private async Task<int> MoveAsync(NeuRailDbContext db, List<string> providers, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.Credentials.Where(row => providers.Contains(row.Kind)).OrderBy(row => row.Name).ToListAsync(cancellationToken).ConfigureAwait(false);
        var assistants = await db.Assistants.ToListAsync(cancellationToken).ConfigureAwait(false);
        var keys = await db.ApiKeys.ToListAsync(cancellationToken).ConfigureAwait(false);
        var assistantNames = assistants.Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Every connection's own name is taken from the start, so a name made for one never is the name of a later one.
        assistantNames.UnionWith(rows.Select(row => row.Name));
        var keyNames = keys.Select(row => row.Name).ToHashSet(ReferenceNames.Comparer);
        var existing = assistants.Select(row => row.Name).ToList();
        var renamedConnections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var renamedAssistants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var moved = 0;

        foreach (var row in rows)
        {
            var kind = kinds.Find(row.Kind)!;
            if (ReadSecrets(row) is not { } secrets)
            {
                // Its secret can't be read here (the key ring changed): it stays whole, and no assistant is made of it.
                // An assistant that has its name and talks through another connection must not answer in its place.
                LogUnreadable(logger, row.Id);
                if (assistants.FirstOrDefault(each => string.Equals(each.Name, row.Name, StringComparison.OrdinalIgnoreCase)) is { } other
                    && !(other.Provider.Length == 0 && string.Equals(other.CredentialName, row.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    var bare = other.Name;
                    other.Name = Unique(Fit(bare, AssistantSuffix), assistantNames, Assistant.MaxNameLength, " ");
                    renamedAssistants[bare] = other.Name;
                }

                continue;
            }

            string? keyName = null;
            if (kind.SecretField is { } field && secrets.TryGetValue(field, out var secret) && !string.IsNullOrEmpty(secret))
            {
                keyName = Unique(KeyName(row.Name), keyNames, ReferenceNames.MaxLength, "_");
                var host = kind.HostOf(new CredentialValues(CredentialRows.ReadSettings(row), new Dictionary<string, string>()));
                db.ApiKeys.Add(new ApiKey
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = row.WorkspaceId,
                    Name = keyName,
                    Description = Description(row.Name),
                    ProtectedValue = vault.Protect(secret),
                    Hosts = host is null ? null : ApiKeyHosts.Write([host]),
                    CreatedAt = row.CreatedAt,
                    UpdatedAt = row.UpdatedAt,
                    ValueSetAt = row.UpdatedAt,
                });
            }

            var users = assistants.Where(each => string.Equals(each.CredentialName, row.Name, StringComparison.OrdinalIgnoreCase) && each.Provider.Length == 0).ToList();
            foreach (var user in users)
            {
                user.Provider = row.Kind;
                user.Settings = row.Settings;
                user.Models = string.IsNullOrWhiteSpace(user.Model) ? null : JsonSerializer.Serialize(new[] { user.Model });
                user.CredentialName = keyName;
            }

            // The connection's own name must go on finding it: an assistant that has the name and talked through it does;
            // one that talked through another connection would answer in its place.
            var name = row.Name;
            var namesake = assistants.FirstOrDefault(each => string.Equals(each.Name, row.Name, StringComparison.OrdinalIgnoreCase));
            if (namesake is not null && !users.Contains(namesake))
            {
                var kept = namesake.Name;
                namesake.Name = Unique(Fit(kept, AssistantSuffix), assistantNames, Assistant.MaxNameLength, " ");
                renamedAssistants[kept] = namesake.Name;
                name = Unique(Fit(row.Name, ConnectionSuffix), assistantNames, Assistant.MaxNameLength, " ");
                renamedConnections[row.Name] = name;
                namesake = null;
            }

            if (namesake is null)
            {
                var models = users.Select(user => user.Model).Where(model => !string.IsNullOrWhiteSpace(model)).Distinct(StringComparer.Ordinal).ToList();
                assistantNames.Add(name);
                db.Assistants.Add(new Assistant
                {
                    Id = Guid.NewGuid(),
                    WorkspaceId = row.WorkspaceId,
                    Name = name,
                    Provider = row.Kind,
                    Settings = row.Settings,
                    Models = models.Count == 0 ? null : JsonSerializer.Serialize(models),
                    Model = models.FirstOrDefault() ?? string.Empty,
                    CredentialName = keyName,
                    CreatedAt = row.CreatedAt,
                    UpdatedAt = row.UpdatedAt,
                });
            }

            db.Credentials.Remove(row);
            moved++;
        }

        if (moved == 0 && renamedAssistants.Count == 0)
        {
            return 0;
        }

        var stores = await db.DocumentStores.Where(store => store.IndexCredential != null).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var store in stores.Where(store => renamedConnections.ContainsKey(store.IndexCredential!)))
        {
            store.IndexCredential = renamedConnections[store.IndexCredential!];
        }

        var movedNames = rows.Where(row => db.Entry(row).State == EntityState.Deleted).Select(row => row.Name).ToList();
        var projects = await db.Projects.Where(project => project.Configuration != null).ToListAsync(cancellationToken).ConfigureAwait(false);
        var changes = projects
            .Select(project => (Project: project, Changed: Configuration(project.Configuration!, existing, movedNames, renamedConnections, renamedAssistants)))
            .Where(each => each.Changed is not null);
        foreach (var (project, changed) in changes)
        {
            project.Configuration = Fitting(project, changed!, logger);
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Type = AuditEventType,
            WorkspaceId = db.CurrentWorkspaceId,
            OccurredAt = timeProvider.GetUtcNow().UtcDateTime,
            Details = JsonSerializer.Serialize(new { connections = moved, renamed = renamedConnections.Count }),
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return moved;
    }

    // A list that no longer fits is never left wider than it was: the project then allows no assistant, and says so in the log.
    private static string Fitting(Project project, string changed, ILogger logger)
    {
        if (changed.Length > Project.MaxConfigurationLength)
        {
            LogNarrowed(logger, project.Id);
            changed = WithNoAssistants(project.Configuration!);
        }

        return changed.Length <= Project.MaxConfigurationLength
            ? changed
            : throw new InvalidOperationException("A project's configuration has no room for its list of assistants.");
    }

    /// <summary>
    /// A project's configuration after the move, or <see langword="null"/> when it needs no change. A connection the
    /// project could use becomes an assistant it can use: when the project limits either list, the connections that its
    /// credential list allowed join its assistant list under their new names, and a list that allowed every assistant
    /// names the ones there were, so the new ones don't come in unasked. A renamed assistant keeps its place.
    /// </summary>
    /// <param name="json">The stored configuration.</param>
    /// <param name="assistants">The assistants there were before the move.</param>
    /// <param name="connections">The connections that moved, by their old names.</param>
    /// <param name="renamedConnections">The connections that got another name.</param>
    /// <param name="renamedAssistants">The assistants that got another name.</param>
    /// <returns>The configuration to store.</returns>
    internal static string? Configuration(
        string json,
        IReadOnlyList<string> assistants,
        IReadOnlyList<string> connections,
        IReadOnlyDictionary<string, string> renamedConnections,
        IReadOnlyDictionary<string, string> renamedAssistants)
    {
        JsonObject? configuration;
        try
        {
            configuration = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (configuration is null)
        {
            return null;
        }

        var changed = false;
        string Now(string name) => renamedAssistants.TryGetValue(name, out var renamed) ? renamed : name;
        string Born(string name) => renamedConnections.TryGetValue(name, out var renamed) ? renamed : name;
        if (Text(configuration["defaultAssistant"]) is { } standard && renamedAssistants.TryGetValue(standard, out var newDefault))
        {
            configuration["defaultAssistant"] = newDefault;
            changed = true;
        }

        var allowedConnections = Names(configuration["credentials"]);
        var allowedAssistants = Names(configuration["assistants"]);
        if (allowedConnections is not null || allowedAssistants is not null)
        {
            var list = (allowedAssistants ?? assistants).Select(Now).ToList();
            list.AddRange(connections
                .Where(name => allowedConnections is null || allowedConnections.Contains(name, StringComparer.OrdinalIgnoreCase))
                .Select(Born)
                .Where(name => !list.Contains(name, StringComparer.OrdinalIgnoreCase)));
            var written = new JsonArray([.. list.Take(Core.Model.ProjectConfiguration.MaxNames).Select(name => (JsonNode?)JsonValue.Create(name))]);
            if (allowedAssistants is null || !allowedAssistants.SequenceEqual(list, StringComparer.Ordinal))
            {
                configuration["assistants"] = written;
                changed = true;
            }
        }

        return changed ? configuration.ToJsonString() : null;

        static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        static List<string>? Names(JsonNode? node) => node is JsonArray array ? [.. array.Select(Text).OfType<string>()] : null;
    }

    private static string WithNoAssistants(string json)
    {
        var configuration = (JsonObject)JsonNode.Parse(json)!;
        configuration["assistants"] = new JsonArray();
        return configuration.ToJsonString();
    }

    // The vault's names follow the reference rule ($api:Name): letters, digits and _, starting with a letter or _.
    internal static string KeyName(string name)
    {
        var text = new StringBuilder();
        foreach (var character in name.Trim())
        {
            text.Append(ReferenceNames.IsPart(character) ? character : '_');
        }

        var made = text.ToString().Trim('_');
        made = made.Length == 0 ? "key" : made;
        made = ReferenceNames.IsStart(made[0]) ? made : "_" + made;
        return made.Length > ReferenceNames.MaxLength ? made[..ReferenceNames.MaxLength] : made;
    }

    private static string Description(string connection)
    {
        var text = $"The key of the assistant {connection}.";
        var clean = new string([.. text.Where(character => !char.IsControl(character))]);
        return clean.Length > ApiKey.MaxDescriptionLength ? clean[..ApiKey.MaxDescriptionLength] : clean;
    }

    private static string Fit(string name, string suffix) =>
        (name.Length + suffix.Length > Assistant.MaxNameLength ? name[..(Assistant.MaxNameLength - suffix.Length)] : name) + suffix;

    // The name, or the name with the first number that makes it one of its own; it joins the names in use.
    private static string Unique(string name, HashSet<string> used, int maxLength, string separator)
    {
        var made = name;
        for (var number = 2; !used.Add(made); number++)
        {
            var tail = separator + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            made = (name.Length + tail.Length > maxLength ? name[..(maxLength - tail.Length)] : name) + tail;
        }

        return made;
    }

    // The stored secrets, none when there are none, or null when this server can't read them.
    private Dictionary<string, string>? ReadSecrets(Credential row)
    {
        if (row.ProtectedSecrets is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(credentials.Unprotect(row.ProtectedSecrets)) ?? [];
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(EventId = 3501, Level = LogLevel.Information, Message = "Moved {Connections} model connection(s) of {Workspaces} workspace(s) to assistants and the vault.")]
    private static partial void LogMoved(ILogger logger, int connections, int workspaces);

    [LoggerMessage(EventId = 3503, Level = LogLevel.Error, Message = "The model connections of the workspace {WorkspaceId} didn't move ({Reason}); they stay as they were and the next start tries again.")]
    private static partial void LogFailed(ILogger logger, Guid workspaceId, string reason);

    [LoggerMessage(EventId = 3504, Level = LogLevel.Warning, Message = "The project {ProjectId} now allows no assistant: its list didn't fit after the move. Set it again in the project's Configuration.")]
    private static partial void LogNarrowed(ILogger logger, Guid projectId);

    [LoggerMessage(EventId = 3502, Level = LogLevel.Warning, Message = "The credential {CredentialId} stays as it is: its secret can't be read on this server.")]
    private static partial void LogUnreadable(ILogger logger, Guid credentialId);
}
