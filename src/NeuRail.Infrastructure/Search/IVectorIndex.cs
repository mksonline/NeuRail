namespace NeuRail.Infrastructure.Search;

/// <summary>
/// Where a store's search index keeps its passages and vectors, and how it finds the closest ones (Q3). The built-in
/// one (<see cref="SqliteVectorIndex"/>) keeps them in NeuRail's database and searches in process; another backend,
/// such as a vector database, replaces it by registering its own. Every call is scoped to the current workspace.
/// </summary>
public interface IVectorIndex
{
    /// <summary>The content hash each indexed file had when it was indexed.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Hash by path.</returns>
    Task<IReadOnlyDictionary<string, string>> FileHashesAsync(Guid storeId, CancellationToken cancellationToken);

    /// <summary>Replaces a file's passages.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="fileHash">The content hash the passages come from.</param>
    /// <param name="chunks">The passages with their unit-length vectors.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when they are saved.</returns>
    Task ReplaceFileAsync(Guid storeId, string path, string fileHash, IReadOnlyList<IndexedChunk> chunks, CancellationToken cancellationToken);

    /// <summary>Removes files' passages.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="paths">The files; a path with no passages is ignored.</param>
    /// <param name="cancellationToken">Cancels the delete.</param>
    /// <returns>A task that completes when they are removed.</returns>
    Task RemoveFilesAsync(Guid storeId, IReadOnlyCollection<string> paths, CancellationToken cancellationToken);

    /// <summary>Removes the store's whole index.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="cancellationToken">Cancels the delete.</param>
    /// <returns>A task that completes when it is removed.</returns>
    Task ClearAsync(Guid storeId, CancellationToken cancellationToken);

    /// <summary>Counts the indexed files and passages.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="cancellationToken">Cancels the count.</param>
    /// <returns>The counts.</returns>
    Task<IndexCounts> CountAsync(Guid storeId, CancellationToken cancellationToken);

    /// <summary>Finds the passages closest to a query.</summary>
    /// <param name="storeId">The store.</param>
    /// <param name="query">The query's unit-length vector.</param>
    /// <param name="covers">Which paths to search.</param>
    /// <param name="count">The most passages to return.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The passages, closest first.</returns>
    /// <exception cref="InvalidOperationException">The index was built with vectors of another length (another model).</exception>
    Task<IReadOnlyList<ChunkHit>> SearchAsync(Guid storeId, float[] query, Func<string, bool> covers, int count, CancellationToken cancellationToken);
}

/// <summary>A passage to index.</summary>
/// <param name="Text">The passage.</param>
/// <param name="Location">Where in the file, if known.</param>
/// <param name="Vector">Its unit-length embedding.</param>
public sealed record IndexedChunk(string Text, string? Location, float[] Vector);

/// <summary>A passage found by <see cref="IVectorIndex.SearchAsync"/>.</summary>
/// <param name="Path">The file's path.</param>
/// <param name="Location">Where in the file, if known.</param>
/// <param name="Text">The passage.</param>
/// <param name="Score">The cosine similarity to the query.</param>
public sealed record ChunkHit(string Path, string? Location, string Text, double Score);

/// <summary>How much a store's index holds.</summary>
/// <param name="Files">Indexed files.</param>
/// <param name="Chunks">Passages.</param>
public sealed record IndexCounts(int Files, int Chunks);
