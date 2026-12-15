using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Gives widgets the chat client of a credential in the current workspace, found by name. It owns the clients it
/// creates (one per credential, kept for the request) and disposes them with the request.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts secrets.</param>
public sealed class CredentialChatClientProvider(NeuRailDbContext db, CredentialKindRegistry kinds, CredentialVault vault) : IChatClientProvider, IDisposable
{
    private readonly Dictionary<string, IChatClient> _clients = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = credential.Name ?? string.Empty;
        if (_clients.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Name == name, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException(
                $"This workspace has no credential named \"{name}\".", "Create it under Credentials, or pick another one in the widget.");
        var (kind, values) = CredentialRows.Open(row, kinds, vault);
        var client = new ProviderErrorChatClient(kind.CreateChatClient(values), name);
        _clients.Add(name, client);
        return client;
    }

    /// <summary>Disposes the clients created for this request.</summary>
    public void Dispose()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _clients.Clear();
    }
}
