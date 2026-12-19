using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Gives the embedding generator of a credential in the current workspace, found by name; like
/// <see cref="CredentialChatClientProvider"/>, it owns the generators and disposes them with the request.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="kinds">The credential kinds.</param>
/// <param name="vault">Decrypts secrets.</param>
public sealed class CredentialEmbeddingProvider(NeuRailDbContext db, CredentialKindRegistry kinds, CredentialVault vault)
    : CredentialClients<IEmbeddingGenerator<string, Embedding<float>>>(db, kinds, vault), IEmbeddingProvider
{
    /// <inheritdoc />
    public Task<IEmbeddingGenerator<string, Embedding<float>>> GetAsync(CredentialRef credential, CancellationToken cancellationToken) =>
        GetClientAsync(credential, cancellationToken);

    /// <inheritdoc />
    private protected override IEmbeddingGenerator<string, Embedding<float>> Create(ICredentialKind kind, CredentialValues values, string name) =>
        new ProviderErrorEmbeddingGenerator(kind.CreateEmbeddingGenerator(values), name);
}
