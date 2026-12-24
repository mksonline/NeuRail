using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>
/// Reads a file of a workspace document store for a server-side reader, such as Data Table's CSV and SQLite reads: a
/// missing store or file becomes a <see cref="WidgetException"/>, and no more than the store file limit is ever read,
/// whatever size the store reports. Text is decoded the way the document parsers decode it.
/// </summary>
/// <param name="stores">The workspace's document stores.</param>
/// <param name="options">The largest store file.</param>
internal sealed class StoreFileReader(IDocumentStores stores, IOptions<DocumentStoreOptions> options)
{
    /// <summary>Decodes text as UTF-8, or as the byte-order mark says.</summary>
    /// <param name="content">The bytes; left open.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text.</returns>
    public static async Task<string> DecodeAsync(Stream content, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the fields that name a store file: the store as <c>$store:Name</c> or its plain name, and the path in it.</summary>
    /// <param name="store">The store.</param>
    /// <param name="path">The path; <c>\\</c> is read as <c>/</c>.</param>
    /// <param name="extensions">The file types allowed.</param>
    /// <param name="what">What the file is, for the messages: <c>a SQLite file</c>.</param>
    /// <returns>The store's name and the path.</returns>
    /// <exception cref="WidgetException">A field is empty, or the file has another type.</exception>
    public static (string Store, string Path) Locate(string? store, string? path, IReadOnlyList<string> extensions, string what)
    {
        var name = ReferenceSyntax.Store.HasReferences(store ?? string.Empty) ? ReferenceSyntax.Store.ReferencedNames(store!).FirstOrDefault() : store?.Trim();
        var file = (path ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(name) || file.Length == 0)
        {
            throw new WidgetException($"Give the store and the path of {what}.", "Pick a store and a file inside it.");
        }

        if (!extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
        {
            throw new WidgetException($"\"{file}\" isn't {what}.", $"Pick a file ending in {string.Join(", ", extensions)}.");
        }

        return (name, file);
    }

    /// <summary>Lists the files directly in a folder; its subfolders are left out.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="folder">The folder inside the store; empty for its top.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The files, and whether the folder may hold more than a listing gives.</returns>
    /// <exception cref="WidgetException">The store or folder doesn't exist, or the store doesn't offer it.</exception>
    public async Task<(IReadOnlyList<StoreItem> Files, bool IsCut)> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        var items = await stores.ListAsync(store, folder, cancellationToken).ConfigureAwait(false);
        return ([.. items.Where(item => !item.IsFolder)], items.Count >= DocumentStoreProvider.MaxEntries);
    }

    /// <summary>Reads a file whole into memory.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The content, at its start; the caller disposes it.</returns>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the file is over the limit.</exception>
    public async Task<MemoryStream> ReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        await using var content = await OpenAsync(store, path, cancellationToken).ConfigureAwait(false);
        var limited = new MemoryStream();
        await CopyLimitedAsync(content, limited, path, cancellationToken).ConfigureAwait(false);
        limited.Position = 0;
        return limited;
    }

    /// <summary>A file's SHA-256, which changes when its content does.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The hash.</returns>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the file is over the limit.</exception>
    public async Task<string> HashAsync(string store, string path, CancellationToken cancellationToken)
    {
        using var content = await ReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        return ArtifactHash.Of(content.GetBuffer().AsSpan(0, (int)content.Length));
    }

    /// <summary>Reads a file as text.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text.</returns>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the file is over the limit.</exception>
    public async Task<string> ReadTextAsync(string store, string path, CancellationToken cancellationToken)
    {
        using var content = await ReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        return await DecodeAsync(content, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies a file to a new local file, which must not exist yet.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="target">The local file to create.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the file is over the limit.</exception>
    public async Task CopyToFileAsync(string store, string path, string target, CancellationToken cancellationToken)
    {
        await using var content = await OpenAsync(store, path, cancellationToken).ConfigureAwait(false);
        await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await CopyLimitedAsync(content, file, path, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Stream> OpenAsync(string store, string path, CancellationToken cancellationToken)
    {
        try
        {
            return await stores.OpenReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        }
        catch (DocumentStoreException exception)
        {
            throw new WidgetException(exception.Message, "Check the store and the file on the Document Stores page.", exception);
        }
    }

    private async Task CopyLimitedAsync(Stream source, Stream target, string path, CancellationToken cancellationToken)
    {
        var max = options.Value.MaxFileBytes;
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > max)
            {
                throw new WidgetException($"\"{path}\" is larger than {max / (1024 * 1024)} MB.", "Use a smaller file, or ask whoever runs this server to raise the store file limit.");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }
}
