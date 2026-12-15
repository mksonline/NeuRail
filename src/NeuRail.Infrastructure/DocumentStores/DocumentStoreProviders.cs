using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>Finds the provider of a kind of document store.</summary>
/// <param name="providers">Every registered provider.</param>
public sealed class DocumentStoreProviders(IEnumerable<DocumentStoreProvider> providers)
{
    /// <summary>The provider of a store's kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The provider.</returns>
    /// <exception cref="InvalidOperationException">No provider serves the kind.</exception>
    public DocumentStoreProvider For(DocumentStoreKind kind) =>
        providers.FirstOrDefault(provider => provider.Handles(kind)) ?? throw new InvalidOperationException($"No document store provider serves {kind}.");
}
