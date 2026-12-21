using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Infrastructure.Artifacts;

/// <summary>
/// Source file fingerprints across sessions (spec §4, DEC-092), in the <c>Fingerprints</c> table: a file's SHA-256 is
/// reused while its size and last-write time (and version tag, when the store has one) are unchanged. A store that
/// gives no time or tag is always hashed again.
/// </summary>
/// <param name="store">The artifact store, for its workspace-fixed database contexts.</param>
/// <param name="time">The clock.</param>
public sealed class SourceFingerprints(FileArtifactStore store, TimeProvider time)
{
    /// <summary>The recorded hash of a file, when it is as recorded.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="storeName">The store's name.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="size">Its size now.</param>
    /// <param name="modified">Its last-write time now, when known.</param>
    /// <param name="etag">Its version tag now, when known.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The hash, or <see langword="null"/>.</returns>
    public async Task<string?> FindAsync(Guid workspaceId, string storeName, string path, long size, DateTimeOffset? modified, string? etag, CancellationToken cancellationToken)
    {
        if (modified is null && etag is null)
        {
            return null;
        }

        await using var db = store.Db(workspaceId);
        var row = await db.Fingerprints.AsNoTracking().FirstOrDefaultAsync(row => row.Store == storeName && row.Path == path, cancellationToken);
        return row is not null && row.Size == size && row.LastWriteUtc == modified?.UtcDateTime && row.ETag == etag ? row.Sha256 : null;
    }

    /// <summary>Records a file's hash with its size, time and tag.</summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="storeName">The store's name.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="size">Its size.</param>
    /// <param name="modified">Its last-write time, when known.</param>
    /// <param name="etag">Its version tag, when known.</param>
    /// <param name="sha256">Its hash.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when it is recorded.</returns>
    public async Task SaveAsync(Guid workspaceId, string storeName, string path, long size, DateTimeOffset? modified, string? etag, string sha256, CancellationToken cancellationToken)
    {
        if (storeName.Length > DocumentStore.MaxNameLength || path.Length > FingerprintRecord.MaxPathLength || etag is { Length: > 200 })
        {
            return;
        }

        await using var db = store.Db(workspaceId);
        var row = await db.Fingerprints.FirstOrDefaultAsync(row => row.Store == storeName && row.Path == path, cancellationToken);
        if (row is null)
        {
            row = new FingerprintRecord { Id = Guid.NewGuid(), Store = storeName, Path = path, Sha256 = sha256 };
            db.Fingerprints.Add(row);
        }

        row.Size = size;
        row.LastWriteUtc = modified?.UtcDateTime;
        row.ETag = etag;
        row.Sha256 = sha256;
        row.CheckedAt = time.GetUtcNow().UtcDateTime;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another step recorded the same file at the same moment; either row is right.
        }
    }
}
