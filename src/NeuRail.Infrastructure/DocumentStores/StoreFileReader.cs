using System.Text;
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

    /// <summary>Reads a file as text.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text.</returns>
    /// <exception cref="WidgetException">The store or file doesn't exist, or the file is over the limit.</exception>
    public async Task<string> ReadTextAsync(string store, string path, CancellationToken cancellationToken)
    {
        await using var content = await OpenAsync(store, path, cancellationToken).ConfigureAwait(false);
        using var limited = new MemoryStream();
        await CopyLimitedAsync(content, limited, path, cancellationToken).ConfigureAwait(false);
        limited.Position = 0;
        return await DecodeAsync(limited, cancellationToken).ConfigureAwait(false);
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
