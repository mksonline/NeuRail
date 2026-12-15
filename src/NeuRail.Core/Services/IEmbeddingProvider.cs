using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Core.Services;

/// <summary>
/// Gives an embedding generator for a credential, as <see cref="IChatClientProvider"/> gives chat clients, so neither
/// widgets nor the search index handle secrets or create HTTP clients. The model comes with each request
/// (<see cref="EmbeddingGenerationOptions.ModelId"/>).
/// </summary>
public interface IEmbeddingProvider
{
    /// <summary>Gets the embedding generator for a credential. The provider owns it: use it, but don't dispose it.</summary>
    /// <param name="credential">The credential.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The generator.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist or can't make embeddings.</exception>
    Task<IEmbeddingGenerator<string, Embedding<float>>> GetAsync(CredentialRef credential, CancellationToken cancellationToken);
}
