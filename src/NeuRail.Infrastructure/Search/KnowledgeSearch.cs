using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Search;

/// <summary>
/// The <see cref="IKnowledgeSearch"/> widgets use: for each store, it embeds the question with the store's own model
/// and searches its <see cref="IVectorIndex"/>, then keeps the closest passages over all stores. Stores are found by
/// name in the current workspace only.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="embeddings">Embeds the question.</param>
/// <param name="index">Holds the passages.</param>
/// <param name="builder">Checks that a Confidential store's model is local.</param>
public sealed class KnowledgeSearch(NeuRailDbContext db, IEmbeddingProvider embeddings, IVectorIndex index, SearchIndexBuilder builder) : IKnowledgeSearch
{
    /// <summary>The most passages one search returns.</summary>
    public const int MaxCount = 50;

    /// <inheritdoc />
    public async Task<IReadOnlyList<KnowledgePassage>> SearchAsync(
        IReadOnlyList<Knowledge> sources, string question, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        count = Math.Clamp(count, 1, MaxCount);
        var passages = new List<KnowledgePassage>();
        foreach (var group in sources.GroupBy(source => NameOf(source.Store), StringComparer.OrdinalIgnoreCase))
        {
            var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Name == group.Key, cancellationToken).ConfigureAwait(false)
                ?? throw new WidgetException($"This workspace has no document store named \"{group.Key}\".", "Add it on the Document Stores page, or pick another store.");
            if (store.IndexedAt is null || string.IsNullOrEmpty(store.IndexCredential) || string.IsNullOrEmpty(store.IndexModel))
            {
                throw new WidgetException(
                    $"The store \"{store.Name}\" has no search index yet.", "On the Document Stores page, open the store's Search index, choose an embedding model and build it.");
            }

            if (await builder.CheckCredentialAsync(store, store.IndexCredential, cancellationToken).ConfigureAwait(false) is { } refused)
            {
                throw new WidgetException(refused, "Choose a local embedding model for the store's search index, and build it again.");
            }

            var generator = await embeddings.GetAsync(new CredentialRef(store.IndexCredential), cancellationToken).ConfigureAwait(false);
            var embedded = await generator.GenerateAsync([question], new EmbeddingGenerationOptions { ModelId = store.IndexModel }, cancellationToken).ConfigureAwait(false);
            var query = Vectors.Normalize(embedded[0].Vector.Span);
            var covers = group.ToList();
            IReadOnlyList<ChunkHit> hits;
            try
            {
                hits = await index.SearchAsync(store.Id, query, path => covers.Any(source => source.Covers(path)), count, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                throw new WidgetException(
                    $"The search index of \"{store.Name}\" was built with another embedding model.", "Build the store's search index again.");
            }

            passages.AddRange(hits.Select(hit => new KnowledgePassage(store.Name, hit.Path, hit.Location, hit.Text, hit.Score)));
        }

        return [.. passages.OrderByDescending(passage => passage.Score).Take(count)];
    }

    private static string NameOf(string store) =>
        store.StartsWith(ReferenceSyntax.Store.Prefix, StringComparison.OrdinalIgnoreCase) ? store[ReferenceSyntax.Store.Prefix.Length..] : store;
}
