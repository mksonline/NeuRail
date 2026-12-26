using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Gives the embedding generator of a credential in the current workspace, found by name; like
/// <see cref="CredentialChatClientProvider"/>, it owns the generators and disposes them with the request.
/// </summary>
/// <param name="connections">Opens a connection by name.</param>
public sealed class CredentialEmbeddingProvider(ModelConnections connections)
    : CredentialClients<IEmbeddingGenerator<string, Embedding<float>>>(connections), IEmbeddingProvider
{
    /// <inheritdoc />
    public Task<IEmbeddingGenerator<string, Embedding<float>>> GetAsync(CredentialRef credential, CancellationToken cancellationToken) =>
        GetClientAsync(credential, cancellationToken);

    /// <inheritdoc />
    private protected override IEmbeddingGenerator<string, Embedding<float>> Create(ICredentialKind kind, CredentialValues values, string name) =>
        new ProviderErrorEmbeddingGenerator(kind.CreateEmbeddingGenerator(values), name);
}
