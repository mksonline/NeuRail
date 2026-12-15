using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>Turns a model server's failures while making embeddings into messages a user can act on, as <see cref="ProviderErrorChatClient"/> does for chat.</summary>
/// <param name="inner">The provider's generator.</param>
/// <param name="credentialName">The credential's name, for the messages.</param>
internal sealed class ProviderErrorEmbeddingGenerator(IEmbeddingGenerator<string, Embedding<float>> inner, string credentialName)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    /// <inheritdoc />
    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GenerateAsync(values, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ProviderErrors.Classify(exception, cancellationToken) is { } failure)
        {
            throw ProviderErrors.Describe(failure, credentialName, options?.ModelId);
        }
    }
}
