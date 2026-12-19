using System.Collections.Concurrent;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// An embedding generator whose model comes with each request (<see cref="EmbeddingGenerationOptions.ModelId"/>), for
/// providers whose clients are made per model; the twin of <see cref="ModelRoutingChatClient"/>.
/// </summary>
/// <param name="create">Creates the generator for a model.</param>
internal sealed class ModelRoutingEmbeddingGenerator(Func<string, IEmbeddingGenerator<string, Embedding<float>>> create)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly ConcurrentDictionary<string, IEmbeddingGenerator<string, Embedding<float>>> _generators = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
        (options?.ModelId is { Length: > 0 } model
            ? _generators.GetOrAdd(model, create)
            : throw new WidgetException("No embedding model was chosen for this credential.", "Set the embedding model in the store's search index, for example text-embedding-3-small."))
        .GenerateAsync(values, options, cancellationToken);

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var generator in _generators.Values)
        {
            generator.Dispose();
        }

        _generators.Clear();
    }
}
