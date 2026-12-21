using System.Net;
using System.Text.Json;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>
/// OneDrive stores (R1.40, Q20): a folder of the connected account's drive, reached through Microsoft Graph with the
/// store's refresh token. Microsoft may hand out a new refresh token on every refresh; it replaces the stored one,
/// encrypted. The token can reach the whole drive, so the store's folder and rules are enforced here, by path.
/// </summary>
/// <param name="client">The OneDrive client.</param>
/// <param name="vault">Encrypts the refresh token.</param>
/// <param name="db">Saves a renewed token.</param>
/// <param name="options">The document store settings.</param>
public sealed class OneDriveStoreProvider(OneDriveClient client, DocumentStoreVault vault, NeuRailDbContext db, IOptions<DocumentStoreOptions> options)
    : CloudStoreProvider(client, vault, db, options)
{
    /// <inheritdoc />
    protected override async Task<StoreTestResult> TestCoreAsync(DocumentStore store, CancellationToken cancellationToken)
    {
        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);
        using var response = await Client.SendAsync(HttpMethod.Get, Item(store.Folder) + "?$select=name,folder", token, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new StoreTestResult(false, $"The folder {StorePaths.Shown(store.Folder)} doesn't exist in this OneDrive.");
        }

        Check(response);
        using var json = await JsonAsync(response, cancellationToken).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("folder", out _))
        {
            return new StoreTestResult(false, $"{StorePaths.Shown(store.Folder)} is a file, not a folder.");
        }

        if (store.CanAdd && !store.TokenAllowsAdding)
        {
            return new StoreTestResult(false, "The folder can be read, but the connection only allows reading: connect again to allow adding files.");
        }

        return new StoreTestResult(true, store.CanAdd ? "The folder can be read, and files can be added." : "The folder can be read.");
    }

    /// <inheritdoc />
    protected override async Task<IReadOnlyList<StoreEntry>> BrowseCoreAsync(DocumentStore store, string folder, CancellationToken cancellationToken)
    {
        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);
        using var response = await Client.SendAsync(
            HttpMethod.Get, Item(folder) + $"/children?$select=name,size,file,folder,lastModifiedDateTime&$top={MaxEntries * 2}", token, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new DocumentStoreException(DocumentStoreError.NotFound, $"The folder {StorePaths.Shown(folder)} doesn't exist.");
        }

        Check(response);
        using var json = await JsonAsync(response, cancellationToken).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("value", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var entries = new List<StoreEntry>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && StorePaths.TryNormalize(name.GetString(), out var safe, out _) && !safe.Contains('/', StringComparison.Ordinal))
            {
                var isFolder = item.TryGetProperty("folder", out _);
                var size = !isFolder && item.TryGetProperty("size", out var bytes) && bytes.TryGetInt64(out var length) ? length : (long?)null;
                var modified = item.TryGetProperty("lastModifiedDateTime", out var at) && at.TryGetDateTime(out var time) ? time.ToUniversalTime() : (DateTime?)null;
                entries.Add(new StoreEntry(safe, safe, isFolder, size, modified));
            }
        }

        return entries;
    }

    /// <inheritdoc />
    protected override async Task<Stream> OpenReadCoreAsync(DocumentStore store, string path, CancellationToken cancellationToken)
    {
        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);
        using (var metadata = await Client.SendAsync(HttpMethod.Get, Item(path) + "?$select=size,file", token, null, cancellationToken).ConfigureAwait(false))
        {
            if (metadata.StatusCode == HttpStatusCode.NotFound)
            {
                throw new DocumentStoreException(DocumentStoreError.NotFound, $"The file {StorePaths.Shown(path)} doesn't exist.");
            }

            Check(metadata);
            using var json = await JsonAsync(metadata, cancellationToken).ConfigureAwait(false);
            if (!json.RootElement.TryGetProperty("file", out _))
            {
                throw new DocumentStoreException(DocumentStoreError.NotFound, $"{StorePaths.Shown(path)} isn't a file.");
            }

            if (json.RootElement.TryGetProperty("size", out var size) && size.TryGetInt64(out var length) && length > MaxFileBytes)
            {
                throw TooLarge(MaxFileBytes);
            }
        }

        // Graph answers with a redirect to a download address that carries its own authorization; HttpClient drops
        // the Authorization header when it follows it.
        using var content = await Client.SendAsync(HttpMethod.Get, Item(path) + "/content", token, null, cancellationToken).ConfigureAwait(false);
        Check(content);
        await using var stream = await content.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await BufferAsync(stream, MaxFileBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task AddCoreAsync(DocumentStore store, string path, Stream content, CancellationToken cancellationToken)
    {
        if (!store.TokenAllowsAdding)
        {
            throw new DocumentStoreException(DocumentStoreError.NotConnected, "The connection only allows reading: connect again to allow adding files.");
        }

        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);

        // Graph would create missing folders on upload; stores don't, so the folder must exist first.
        var parent = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : string.Empty;
        using (var folder = await Client.SendAsync(HttpMethod.Get, Item(parent) + "?$select=folder", token, null, cancellationToken).ConfigureAwait(false))
        {
            if (folder.StatusCode == HttpStatusCode.NotFound)
            {
                throw new DocumentStoreException(DocumentStoreError.NotFound, "The file's folder doesn't exist; stores don't create folders.");
            }

            Check(folder);
        }

        await using var buffered = await BufferAsync(content, Math.Min(MaxFileBytes, MaxAddBytes), cancellationToken).ConfigureAwait(false);
        using var body = new StreamContent(buffered);
        using var response = await Client.SendAsync(HttpMethod.Put, Item(path) + "/content?@microsoft.graph.conflictBehavior=fail", token, body, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new DocumentStoreException(DocumentStoreError.AlreadyExists, $"{StorePaths.Shown(path)} already exists; stores never overwrite a file.");
        }

        Check(response);
    }

    // me/drive/root, or me/drive/root:/a/b: with each name escaped.
    private static string Item(string path) =>
        path.Length == 0 ? "me/drive/root" : $"me/drive/root:/{string.Join('/', StorePaths.Names(path).Select(Uri.EscapeDataString))}:";
}
