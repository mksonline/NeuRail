using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Opens the connection to a model server that a name stands for, in the current workspace: the one place that turns a
/// name into a kind, its values and whether it is local. The chat, embedding and speech clients, the search index and
/// the ontology helper all go through it, so a rule about who may reach a server holds for each of them.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts secrets.</param>
public sealed class ModelConnections(NeuRailDbContext db, CredentialKindRegistry kinds, CredentialVault vault)
{
    /// <summary>Whether data sent through a connection stays on this computer or the private network.</summary>
    /// <param name="name">The connection's name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns><see langword="null"/> when the workspace has no connection of that name; no secret is read.</returns>
    public async Task<bool?> IsLocalAsync(string? name, CancellationToken cancellationToken)
    {
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false);
        return row is null ? null : CredentialRows.IsLocal(row, kinds);
    }

    /// <summary>Opens a connection: its kind and its values, with the secrets decrypted.</summary>
    /// <param name="name">The connection's name.</param>
    /// <param name="advice">What to do when the workspace has none of that name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The open connection. It never leaves the server.</returns>
    /// <exception cref="WidgetException">There is no such connection, or it can't be opened or used.</exception>
    public async Task<ModelConnection> OpenAsync(string? name, string advice, CancellationToken cancellationToken)
    {
        name ??= string.Empty;
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"This workspace has no credential named \"{name}\".", advice);
        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        return new ModelConnection(row.Name, kind, values);
    }
}

/// <summary>An open connection to a model server, secrets included. It never leaves the server.</summary>
/// <param name="Name">The name it was found by.</param>
/// <param name="Kind">What kind of server it is.</param>
/// <param name="Values">Its address and secrets.</param>
public sealed record ModelConnection(string Name, ICredentialKind Kind, CredentialValues Values)
{
    /// <summary>Whether data sent through it stays on this computer or the private network.</summary>
    public bool IsLocal => Kind.IsLocal(Values);
}
