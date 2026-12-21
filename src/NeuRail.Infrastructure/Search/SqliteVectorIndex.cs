using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Search;

/// <summary>
/// The built-in <see cref="IVectorIndex"/>: passages and vectors in the <c>SearchChunks</c> table, searched in process by
/// reading the store's vectors once per query and keeping the closest (Q3, brute force; fine to about 100,000 passages
/// per store). The workspace query filter scopes every read.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
public sealed class SqliteVectorIndex(NeuRailDbContext db) : IVectorIndex
{
    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, string>> FileHashesAsync(Guid storeId, CancellationToken cancellationToken)
    {
        var rows = await db.SearchChunks.AsNoTracking().Where(row => row.StoreId == storeId)
            .Select(row => new { row.Path, row.FileHash }).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false);
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            hashes[row.Path] = row.FileHash;
        }

        return hashes;
    }

    /// <inheritdoc />
    public async Task ReplaceFileAsync(Guid storeId, string path, string fileHash, IReadOnlyList<IndexedChunk> chunks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        await db.SearchChunks.Where(row => row.StoreId == storeId && row.Path == path).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var rows = chunks.Select((chunk, ordinal) => new SearchChunk
        {
            StoreId = storeId,
            Path = path,
            FileHash = fileHash,
            Ordinal = ordinal,
            Location = chunk.Location,
            Text = chunk.Text,
            Vector = Vectors.ToBytes(chunk.Vector),
        }).ToList();
        db.SearchChunks.AddRange(rows);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Stop tracking only what was added, so a large build doesn't hold every passage, and the caller's rows stay tracked.
        foreach (var row in rows)
        {
            db.Entry(row).State = EntityState.Detached;
        }
    }

    /// <inheritdoc />
    public async Task RemoveFilesAsync(Guid storeId, IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (var batch in paths.Chunk(200))
        {
            await db.SearchChunks.Where(row => row.StoreId == storeId && batch.Contains(row.Path)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task ClearAsync(Guid storeId, CancellationToken cancellationToken) =>
        db.SearchChunks.Where(row => row.StoreId == storeId).ExecuteDeleteAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IndexCounts> CountAsync(Guid storeId, CancellationToken cancellationToken)
    {
        var chunks = db.SearchChunks.AsNoTracking().Where(row => row.StoreId == storeId);
        return new IndexCounts(
            await chunks.Select(row => row.Path).Distinct().CountAsync(cancellationToken).ConfigureAwait(false),
            await chunks.CountAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChunkHit>> SearchAsync(Guid storeId, float[] query, Func<string, bool> covers, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(covers);
        var best = new PriorityQueue<long, double>(count + 1);
        var rows = db.SearchChunks.AsNoTracking().Where(row => row.StoreId == storeId)
            .Select(row => new { row.Id, row.Path, row.Vector }).AsAsyncEnumerable();
        await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (!covers(row.Path))
            {
                continue;
            }

            var score = Vectors.Similarity(query, row.Vector)
                ?? throw new InvalidOperationException("The search index was built with another embedding model.");
            best.Enqueue(row.Id, score);
            if (best.Count > count)
            {
                best.Dequeue();
            }
        }

        var scores = new Dictionary<long, double>();
        while (best.TryDequeue(out var id, out var score))
        {
            scores[id] = score;
        }

        var ids = scores.Keys.ToList();
        var hits = await db.SearchChunks.AsNoTracking().Where(row => ids.Contains(row.Id))
            .Select(row => new { row.Id, row.Path, row.Location, row.Text }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. hits.Select(hit => new ChunkHit(hit.Path, hit.Location, hit.Text, scores[hit.Id])).OrderByDescending(hit => hit.Score)];
    }
}
