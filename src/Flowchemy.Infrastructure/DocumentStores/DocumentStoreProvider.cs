using Flowchemy.Infrastructure.Data;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>
/// Reaches the files of one kind of document store (R1.40, DEC-043). The public methods apply every store rule first:
/// the path rules, subfolders, hidden names, file types, the size limit and read-only stores. A provider then works only
/// with paths that passed them, relative to its root or drive, and must also refuse links that leave the store.
/// </summary>
/// <remarks>
/// Designed for inheritance: a provider implements the <c>Core</c> methods for its kind. Its exceptions are
/// <see cref="DocumentStoreException"/>s whose messages name paths inside the store only.
/// </remarks>
public abstract class DocumentStoreProvider
{
    /// <summary>The most entries Browse lists.</summary>
    public const int MaxEntries = 500;

    /// <summary>Creates the provider.</summary>
    /// <param name="options">The document store settings.</param>
    protected DocumentStoreProvider(IOptions<DocumentStoreOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        MaxFileBytes = options.Value.MaxFileBytes;
    }

    /// <summary>The largest file a store reads or adds.</summary>
    protected long MaxFileBytes { get; }

    /// <summary>Whether this provider serves a kind of store.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public abstract bool Handles(DocumentStoreKind kind);

    /// <summary>Checks that the store's folder exists and can be read, and written when the store adds files.</summary>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>What the check found; a failure is a result, not an exception.</returns>
    public async Task<StoreTestResult> TestAsync(DocumentStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        try
        {
            return await TestCoreAsync(store, cancellationToken).ConfigureAwait(false);
        }
        catch (DocumentStoreException exception)
        {
            return new StoreTestResult(false, exception.Message);
        }
    }

    /// <summary>Lists a folder of the store: its files of the store's types and, when allowed, its subfolders.</summary>
    /// <param name="store">The store.</param>
    /// <param name="folder">The folder inside the store; empty for the store's own folder.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>Folders first, then files, each by name; at most <see cref="MaxEntries"/>.</returns>
    /// <exception cref="DocumentStoreException">The path or the store's rules refuse it, or the folder can't be read.</exception>
    public async Task<IReadOnlyList<StoreEntry>> BrowseAsync(DocumentStore store, string? folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var path = Normalize(folder);
        if (path.Length > 0 && !store.IncludeSubfolders)
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "This store doesn't include subfolders.");
        }

        if (StorePaths.Names(path).Any(StorePaths.IsHidden))
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "Hidden folders aren't offered.");
        }

        var types = store.FileTypeList;
        var entries = await BrowseCoreAsync(store, StorePaths.Combine(store.Folder, path), cancellationToken).ConfigureAwait(false);
        return [.. entries
            .Where(entry => !StorePaths.IsHidden(entry.Name) && (entry.IsFolder ? store.IncludeSubfolders : StorePaths.HasType(entry.Name, types)))
            .Select(entry => entry with { Path = StorePaths.Combine(path, entry.Name) })
            .OrderByDescending(entry => entry.IsFolder)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxEntries)];
    }

    /// <summary>Opens a file of the store for reading.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file's path inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The file's content; the caller disposes it.</returns>
    /// <exception cref="DocumentStoreException">The path or the store's rules refuse it, or the file is missing or too large.</exception>
    public Task<Stream> OpenReadAsync(DocumentStore store, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        return OpenReadCoreAsync(store, StorePaths.Combine(store.Folder, CheckFile(store, path)), cancellationToken);
    }

    /// <summary>Adds a new file to the store; an existing file is never overwritten.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The new file's path inside the store; its folder must exist.</param>
    /// <param name="content">The content, at most the file size limit.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the file is written.</returns>
    /// <exception cref="DocumentStoreException">The store only reads, the path or rules refuse it, the file exists or is too large.</exception>
    public Task AddAsync(DocumentStore store, string path, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(content);
        if (!store.CanAdd)
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "This store only reads files.");
        }

        return AddCoreAsync(store, StorePaths.Combine(store.Folder, CheckFile(store, path)), content, cancellationToken);
    }

    /// <summary>
    /// Adds a file the user uploads on the Document Stores page to an uploaded-files store. The user manages that
    /// store's files, so "read and add" (which governs widgets) doesn't apply; every other rule does, and nothing is
    /// overwritten.
    /// </summary>
    /// <param name="store">The uploaded-files store.</param>
    /// <param name="path">The new file's path inside the store.</param>
    /// <param name="content">The file's content.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the file is added.</returns>
    /// <exception cref="DocumentStoreException">The store isn't an uploaded-files store, the file exists, or the path breaks a rule.</exception>
    public Task UploadAsync(DocumentStore store, string path, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(content);
        if (store.Kind != DocumentStoreKind.Uploaded)
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "Only uploaded-files stores take uploads.");
        }

        return AddCoreAsync(store, StorePaths.Combine(store.Folder, CheckFile(store, path)), content, cancellationToken);
    }

    /// <summary>Checks the store as <see cref="TestAsync"/> describes.</summary>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>What the check found.</returns>
    protected abstract Task<StoreTestResult> TestCoreAsync(DocumentStore store, CancellationToken cancellationToken);

    /// <summary>Lists a folder's entries, unfiltered; the base class applies the store's rules.</summary>
    /// <param name="store">The store.</param>
    /// <param name="folder">The folder relative to the root or drive, already checked.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The entries, with their names as <see cref="StoreEntry.Path"/>.</returns>
    protected abstract Task<IReadOnlyList<StoreEntry>> BrowseCoreAsync(DocumentStore store, string folder, CancellationToken cancellationToken);

    /// <summary>Opens a file, refusing one larger than <see cref="MaxFileBytes"/>.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file relative to the root or drive, already checked.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The content.</returns>
    protected abstract Task<Stream> OpenReadCoreAsync(DocumentStore store, string path, CancellationToken cancellationToken);

    /// <summary>Writes a new file, failing when it exists or is larger than <see cref="MaxFileBytes"/>.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The file relative to the root or drive, already checked.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the file is written.</returns>
    protected abstract Task AddCoreAsync(DocumentStore store, string path, Stream content, CancellationToken cancellationToken);

    /// <summary>Reads at most <see cref="MaxFileBytes"/> into memory.</summary>
    /// <param name="content">The content.</param>
    /// <param name="limit">The most bytes allowed.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>The content, rewound.</returns>
    /// <exception cref="DocumentStoreException">The content is longer than the limit.</exception>
    protected static async Task<MemoryStream> BufferAsync(Stream content, long limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                await buffer.DisposeAsync().ConfigureAwait(false);
                throw TooLarge(limit);
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        buffer.Position = 0;
        return buffer;
    }

    /// <summary>The error for a file over the limit.</summary>
    /// <param name="limit">The limit in bytes.</param>
    /// <returns>The exception to throw.</returns>
    protected static DocumentStoreException TooLarge(long limit) =>
        new(DocumentStoreError.TooLarge, $"The file is larger than {limit / (1024 * 1024.0):0.#} MB, the limit.");

    private static string Normalize(string? path) =>
        StorePaths.TryNormalize(path, out var normalized, out var problem)
            ? normalized
            : throw new DocumentStoreException(DocumentStoreError.InvalidPath, problem!);

    /// <summary>Checks a file path against the store's rules: a file, inside the store, visible, of an offered type.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The path inside the store.</param>
    /// <returns>The normalized path.</returns>
    /// <exception cref="DocumentStoreException">The path breaks a rule.</exception>
    protected static string CheckFile(DocumentStore store, string? path)
    {
        var file = Normalize(path);
        var names = StorePaths.Names(file);
        if (names.Length == 0)
        {
            throw new DocumentStoreException(DocumentStoreError.InvalidPath, "Name a file.");
        }

        if (names.Length > 1 && !store.IncludeSubfolders)
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "This store doesn't include subfolders.");
        }

        if (names.Any(StorePaths.IsHidden))
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, "Hidden files and folders aren't offered.");
        }

        if (!StorePaths.HasType(names[^1], store.FileTypeList))
        {
            throw new DocumentStoreException(DocumentStoreError.NotAllowed, $"This store offers only {string.Join(", ", store.FileTypeList)} files.");
        }

        return file;
    }
}
