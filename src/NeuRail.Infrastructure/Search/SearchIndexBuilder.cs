using System.Diagnostics;
using System.Security.Cryptography;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Search;

/// <summary>
/// Builds and refreshes a document store's search index (R2.1, R2.2): it reads every file the store offers that a
/// parser can read, splits it (<see cref="TextChunker"/>), embeds the passages with the store's embedding model and
/// saves them in the <see cref="IVectorIndex"/>. Files whose content hash is unchanged are skipped, and files the store
/// no longer offers are removed.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="providers">Reads the stores.</param>
/// <param name="parsers">Reads the files.</param>
/// <param name="embeddings">Makes the embeddings.</param>
/// <param name="index">Keeps the passages.</param>
/// <param name="kinds">Says whether a credential is local.</param>
/// <param name="timeProvider">The clock.</param>
public sealed class SearchIndexBuilder(
    NeuRailDbContext db,
    DocumentStoreProviders providers,
    DocumentParserRegistry parsers,
    IEmbeddingProvider embeddings,
    IVectorIndex index,
    CredentialKindRegistry kinds,
    TimeProvider timeProvider)
{
    /// <summary>The most files one store's index holds.</summary>
    public const int MaxFiles = 1000;

    /// <summary>The most passages one store's index holds (Q3).</summary>
    public const int MaxChunks = 100_000;

    /// <summary>How many passages go to the embedding model in one call.</summary>
    public const int BatchSize = 32;

    /// <summary>Checks that a credential may make a store's embeddings: it exists, and a Confidential store's is local (R2.8).</summary>
    /// <param name="store">The store.</param>
    /// <param name="credential">The credential's name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <param name="sensitivity">The sensitivity to check for; the store's own when <see langword="null"/>.</param>
    /// <returns>The problem, or <see langword="null"/> when it may.</returns>
    public async Task<string?> CheckCredentialAsync(
        DocumentStore store, string credential, CancellationToken cancellationToken, Sensitivity? sensitivity = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        var row = await db.Credentials.AsNoTracking().FirstOrDefaultAsync(row => row.Name == credential, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return $"This workspace has no credential named \"{credential}\".";
        }

        return (sensitivity ?? store.Sensitivity) == Sensitivity.Confidential && !CredentialRows.IsLocal(row, kinds)
            ? $"\"{store.Name}\" is Confidential, so its passages may only go to a local embedding model; \"{credential}\" is external."
            : null;
    }

    /// <summary>Builds or refreshes a store's index.</summary>
    /// <param name="store">The store, tracked: its <see cref="DocumentStore.IndexedAt"/> is updated.</param>
    /// <param name="cancellationToken">Cancels the build; files done so far stay indexed.</param>
    /// <returns>What was done, with a problem per file that couldn't be indexed.</returns>
    /// <exception cref="DocumentStoreException">The store has no index settings, may not use its credential, or can't be listed.</exception>
    /// <exception cref="WidgetException">The embedding model can't be reached; the build stops.</exception>
    public async Task<IndexBuildResult> BuildAsync(DocumentStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrEmpty(store.IndexCredential) || string.IsNullOrEmpty(store.IndexModel))
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "Choose the search index's connection and embedding model first.");
        }

        if (await CheckCredentialAsync(store, store.IndexCredential, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, refused);
        }

        var watch = Stopwatch.StartNew();
        var provider = providers.For(store.Kind);
        var files = await ListFilesAsync(provider, store, cancellationToken).ConfigureAwait(false);
        var problems = new List<IndexFileProblem>();
        if (files.Count > MaxFiles)
        {
            problems.Add(new IndexFileProblem(string.Empty, $"The store offers {files.Count} files; the index takes the first {MaxFiles}."));
            files = files[..MaxFiles];
        }

        var known = await index.FileHashesAsync(store.Id, cancellationToken).ConfigureAwait(false);
        var removed = known.Keys.Except(files, StringComparer.Ordinal).ToList();
        await index.RemoveFilesAsync(store.Id, removed, cancellationToken).ConfigureAwait(false);

        var generator = await embeddings.GetAsync(new CredentialRef(store.IndexCredential), cancellationToken).ConfigureAwait(false);
        var options = new EmbeddingGenerationOptions { ModelId = store.IndexModel };
        var chunkCount = (await index.CountAsync(store.Id, cancellationToken).ConfigureAwait(false)).Chunks;
        int indexed = 0, unchanged = 0;
        foreach (var path in files)
        {
            var parser = parsers.Find(path)!;
            byte[] content;
            try
            {
                await using var stream = await provider.OpenReadAsync(store, path, cancellationToken).ConfigureAwait(false);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
                content = memory.ToArray();
            }
            catch (DocumentStoreException exception)
            {
                problems.Add(new IndexFileProblem(path, exception.Message));
                continue;
            }

            var hash = Convert.ToHexStringLower(SHA256.HashData(content));
            if (known.TryGetValue(path, out var previous) && previous == hash)
            {
                unchanged++;
                continue;
            }

            IReadOnlyList<TextChunk> chunks;
            try
            {
                using var memory = new MemoryStream(content, writable: false);
                chunks = TextChunker.Split((await parser.ParseAsync(memory, path, cancellationToken).ConfigureAwait(false)).Content);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                problems.Add(new IndexFileProblem(path, exception is WidgetException widget ? widget.Message : "NeuRail couldn't read the file."));
                continue;
            }

            if (chunkCount + chunks.Count > MaxChunks)
            {
                problems.Add(new IndexFileProblem(path, $"The index is full: a store's index holds at most {MaxChunks:N0} passages."));
                continue;
            }

            var vectors = new List<IndexedChunk>(chunks.Count);
            foreach (var batch in chunks.Chunk(BatchSize))
            {
                var generated = await generator.GenerateAsync(batch.Select(chunk => chunk.Text), options, cancellationToken).ConfigureAwait(false);
                vectors.AddRange(batch.Zip(generated, (chunk, embedding) => new IndexedChunk(chunk.Text, chunk.Location, Vectors.Normalize(embedding.Vector.Span))));
            }

            await index.ReplaceFileAsync(store.Id, path, hash, vectors, cancellationToken).ConfigureAwait(false);
            chunkCount += vectors.Count;
            indexed++;
        }

        store.IndexedAt = timeProvider.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var counts = await index.CountAsync(store.Id, cancellationToken).ConfigureAwait(false);
        return new IndexBuildResult(files.Count, indexed, unchanged, removed.Count, counts.Files, counts.Chunks, problems, watch.Elapsed);
    }

    // Every file of the store a parser can read, through its folders when it includes subfolders.
    private async Task<List<string>> ListFilesAsync(DocumentStoreProvider provider, DocumentStore store, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var folders = new Queue<string>([string.Empty]);
        while (folders.TryDequeue(out var folder) && files.Count <= MaxFiles)
        {
            foreach (var entry in await provider.BrowseAsync(store, folder, cancellationToken).ConfigureAwait(false))
            {
                if (entry.IsFolder)
                {
                    if (StorePaths.Names(entry.Path).Length < StorePaths.MaxDepth)
                    {
                        folders.Enqueue(entry.Path);
                    }
                }
                else if (parsers.Find(entry.Path) is not null)
                {
                    files.Add(entry.Path);
                }
            }
        }

        return files;
    }
}

/// <summary>What a build of a search index did.</summary>
/// <param name="Files">Files the store offers that NeuRail can read.</param>
/// <param name="Indexed">Files read and embedded in this build.</param>
/// <param name="Unchanged">Files skipped because their content hasn't changed.</param>
/// <param name="Removed">Files removed from the index because the store no longer offers them.</param>
/// <param name="IndexedFiles">Files in the index now.</param>
/// <param name="Chunks">Passages in the index now.</param>
/// <param name="Problems">Files that couldn't be indexed, with the reason.</param>
/// <param name="Took">How long the build took.</param>
public sealed record IndexBuildResult(
    int Files, int Indexed, int Unchanged, int Removed, int IndexedFiles, int Chunks, IReadOnlyList<IndexFileProblem> Problems, TimeSpan Took);

/// <summary>A file a build couldn't index.</summary>
/// <param name="Path">The file; empty for a problem with the whole store.</param>
/// <param name="Message">Why.</param>
public sealed record IndexFileProblem(string Path, string Message);
