using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Gives widgets the chat client of a credential in the current workspace, found by name. It owns the clients it
/// creates (one per credential, kept for the request) and disposes them with the request.
/// </summary>
/// <param name="connections">Opens a connection by name.</param>
public sealed class CredentialChatClientProvider(ModelConnections connections)
    : CredentialClients<IChatClient>(connections), IChatClientProvider
{
    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => GetClientAsync(credential, cancellationToken);

    /// <inheritdoc />
    private protected override IChatClient Create(ICredentialKind kind, CredentialValues values, string name) =>
        new ProviderErrorChatClient(kind.CreateChatClient(values), name);
}
