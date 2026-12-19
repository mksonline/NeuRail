using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Gives widgets the chat client of a credential in the current workspace, found by name. It owns the clients it
/// creates (one per credential, kept for the request) and disposes them with the request.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts secrets.</param>
public sealed class CredentialChatClientProvider(NeuRailDbContext db, CredentialKindRegistry kinds, CredentialVault vault)
    : CredentialClients<IChatClient>(db, kinds, vault), IChatClientProvider
{
    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => GetClientAsync(credential, cancellationToken);

    /// <inheritdoc />
    private protected override IChatClient Create(ICredentialKind kind, CredentialValues values, string name) =>
        new ProviderErrorChatClient(kind.CreateChatClient(values), name);
}
