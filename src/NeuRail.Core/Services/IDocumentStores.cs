using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Reaches the workspace's document stores by name (R1.40, DEC-043): a widget's store field holds <c>$store:Name</c>
/// and a separate field the path inside the store. Every store rule (the path guard, subfolders, file types, the size
/// limit, read or read and add) is applied behind this interface, so widgets never see a server path.
/// </summary>
public interface IDocumentStores
{
    /// <summary>Lists the files directly in a folder of a store (and its subfolders, when the store allows them).</summary>
    /// <param name="store">The store's name, without <c>$store:</c>.</param>
    /// <param name="folder">A folder inside the store, <c>/</c>-separated; empty for its top.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The folder's files and subfolders, folders first.</returns>
    /// <exception cref="WidgetException">The store doesn't exist, isn't allowed, or the folder can't be read.</exception>
    Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken);

    /// <summary>Opens a file of a store for reading.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The file's content; the caller disposes it.</returns>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the path breaks a store rule.</exception>
    Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken);

    /// <summary>Adds a new file to a store that reads and adds; an existing file is never overwritten.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The new file's path inside the store.</param>
    /// <param name="content">The file's content.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <exception cref="WidgetException">The store only reads, the file exists, or the path breaks a store rule.</exception>
    Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// The store's privacy label (DEC-099), so what a widget reads carries it and a file never goes to a store labelled
    /// lower than the file. The default implementation doesn't know and returns <see langword="null"/>.
    /// </summary>
    /// <param name="store">The store's name, with or without <c>$store:</c>.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The store's label; <see langword="null"/> when unknown.</returns>
    /// <exception cref="WidgetException">The store doesn't exist.</exception>
    Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken) => Task.FromResult<Sensitivity?>(null);
}

/// <summary>A file or folder in a document store.</summary>
/// <param name="Path">Its path inside the store, <c>/</c>-separated.</param>
/// <param name="IsFolder">Whether it is a folder.</param>
/// <param name="Size">Its size in bytes; <see langword="null"/> for a folder.</param>
public sealed record StoreItem(string Path, bool IsFolder, long? Size)
{
    /// <summary>When the file last changed, when the store knows (DEC-092): with the size it lets a fingerprint skip re-hashing.</summary>
    public DateTimeOffset? Modified { get; init; }

    /// <summary>The store's version tag of the file (OneDrive, Google Drive), when it has one.</summary>
    public string? ETag { get; init; }
}
