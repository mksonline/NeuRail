using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>
/// Reaches a folder of the connected account's Google Drive (Q15) through the Drive API v3. Drive finds files by id, so
/// a path is resolved one folder at a time from My Drive's root. Google Docs, Sheets and Slides are offered as
/// <c>.docx</c>, <c>.xlsx</c> and <c>.pptx</c> and exported when read; other Google file types are left out. Drive
/// allows two files of the same name in a folder: the first one counts, the others aren't offered.
/// </summary>
/// <param name="client">The Google Drive client.</param>
/// <param name="vault">Decrypts and encrypts the refresh token.</param>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="options">The document store settings.</param>
public sealed class GoogleDriveStoreProvider(GoogleDriveClient client, DocumentStoreVault vault, NeuRailDbContext db, IOptions<DocumentStoreOptions> options)
    : CloudStoreProvider(client, vault, db, options)
{
    private const string FolderType = "application/vnd.google-apps.folder";

    // Google's own file types that export to an Office format the parsers read, with the extension they're offered as.
    private static readonly Dictionary<string, (string Extension, string ExportType)> Exports = new(StringComparer.Ordinal)
    {
        ["application/vnd.google-apps.document"] = (".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
        ["application/vnd.google-apps.spreadsheet"] = (".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
        ["application/vnd.google-apps.presentation"] = (".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
    };

    /// <inheritdoc />
    protected override async Task<StoreTestResult> TestCoreAsync(DocumentStore store, CancellationToken cancellationToken)
    {
        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);
        var folder = await ResolveAsync(token, store.Folder, cancellationToken).ConfigureAwait(false);
        if (folder is null)
        {
            return new StoreTestResult(false, $"The folder {StorePaths.Shown(store.Folder)} doesn't exist in this Google Drive.");
        }

        if (!folder.IsFolder)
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
        var item = await ResolveAsync(token, folder, cancellationToken).ConfigureAwait(false);
        if (item is not { IsFolder: true })
        {
            throw new DocumentStoreException(DocumentStoreError.NotFound, $"The folder {StorePaths.Shown(folder)} doesn't exist.");
        }

        return [.. (await ChildrenAsync(token, item.Id, cancellationToken).ConfigureAwait(false))
            .Select(child => new StoreEntry(child.Name, child.Name, child.IsFolder, child.IsFolder ? null : child.Size, child.ModifiedAt))];
    }

    /// <inheritdoc />
    protected override async Task<Stream> OpenReadCoreAsync(DocumentStore store, string path, CancellationToken cancellationToken)
    {
        var token = await AccessTokenAsync(store, cancellationToken).ConfigureAwait(false);
        var item = await ResolveAsync(token, path, cancellationToken).ConfigureAwait(false);
        if (item is null || item.IsFolder)
        {
            throw new DocumentStoreException(DocumentStoreError.NotFound, $"The file {StorePaths.Shown(path)} doesn't exist.");
        }

        if (item.Size > MaxFileBytes)
        {
            throw TooLarge(MaxFileBytes);
        }

        var address = item.ExportType is { } export
            ? $"files/{Uri.EscapeDataString(item.Id)}/export?mimeType={Uri.EscapeDataString(export)}"
            : $"files/{Uri.EscapeDataString(item.Id)}?alt=media";
        using var content = await Client.SendAsync(HttpMethod.Get, address, token, null, cancellationToken).ConfigureAwait(false);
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
        var slash = path.LastIndexOf('/');
        var (parentPath, name) = slash < 0 ? (string.Empty, path) : (path[..slash], path[(slash + 1)..]);
        var parent = await ResolveAsync(token, parentPath, cancellationToken).ConfigureAwait(false);
        if (parent is not { IsFolder: true })
        {
            throw new DocumentStoreException(DocumentStoreError.NotFound, "The file's folder doesn't exist; stores don't create folders.");
        }

        // Drive has no "fail if it exists": check first. Two adds at the same moment could still both land.
        if ((await ChildrenAsync(token, parent.Id, cancellationToken).ConfigureAwait(false)).Any(child => string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DocumentStoreException(DocumentStoreError.AlreadyExists, $"{StorePaths.Shown(path)} already exists; stores never overwrite a file.");
        }

        await using var buffered = await BufferAsync(content, Math.Min(MaxFileBytes, MaxAddBytes), cancellationToken).ConfigureAwait(false);
        var metadata = JsonSerializer.Serialize(new Dictionary<string, object> { ["name"] = name, ["parents"] = new[] { parent.Id } });
        using var body = new MultipartContent("related")
        {
            new StringContent(metadata, Encoding.UTF8, "application/json"),
            new StreamContent(buffered) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } },
        };
        using var response = await Client.SendAsync(
            HttpMethod.Post, new Uri(((GoogleDriveClient)Client).UploadBase, "files?uploadType=multipart&fields=id").AbsoluteUri, token, body, cancellationToken).ConfigureAwait(false);
        Check(response);
    }

    // The item at a path from My Drive's root ("" is the root), or null when a name on the way is missing.
    private async Task<DriveItem?> ResolveAsync(string token, string path, CancellationToken cancellationToken)
    {
        var current = new DriveItem("root", string.Empty, true, null, null, null);
        foreach (var name in StorePaths.Names(path))
        {
            if (!current.IsFolder)
            {
                return null;
            }

            var children = await ChildrenAsync(token, current.Id, cancellationToken).ConfigureAwait(false);
            var next = children.FirstOrDefault(child => string.Equals(child.Name, name, StringComparison.Ordinal))
                ?? children.FirstOrDefault(child => string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    // The files and folders directly in a folder, with the names they're offered as.
    private async Task<List<DriveItem>> ChildrenAsync(string token, string folderId, CancellationToken cancellationToken)
    {
        var query = $"'{folderId.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}' in parents and trashed = false";
        var address = $"files?q={Uri.EscapeDataString(query)}&fields={Uri.EscapeDataString("files(id,name,mimeType,size,modifiedTime)")}&pageSize={Math.Min(MaxEntries * 2, 1000)}&orderBy=folder,name";
        using var response = await Client.SendAsync(HttpMethod.Get, address, token, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new DocumentStoreException(DocumentStoreError.NotFound, "The folder doesn't exist.");
        }

        Check(response);
        using var json = await JsonAsync(response, cancellationToken).ConfigureAwait(false);
        var items = new List<DriveItem>();
        if (!json.RootElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
        {
            return items;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.EnumerateArray())
        {
            var id = CloudDriveClient.Text(file, "id");
            var name = CloudDriveClient.Text(file, "name");
            var type = CloudDriveClient.Text(file, "mimeType") ?? string.Empty;
            var isFolder = type == FolderType;
            var export = Exports.TryGetValue(type, out var found) ? found : ((string Extension, string ExportType)?)null;
            if (id is null || name is null || (!isFolder && export is null && type.StartsWith("application/vnd.google-apps.", StringComparison.Ordinal)))
            {
                continue;
            }

            var offered = export is { } office && !name.EndsWith(office.Extension, StringComparison.OrdinalIgnoreCase) ? name + office.Extension : name;
            if (!StorePaths.TryNormalize(offered, out var safe, out _) || safe.Contains('/', StringComparison.Ordinal) || !seen.Add(safe))
            {
                continue;
            }

            var size = long.TryParse(CloudDriveClient.Text(file, "size"), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : (long?)null;
            var modified = DateTime.TryParse(CloudDriveClient.Text(file, "modifiedTime"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var at) ? at : (DateTime?)null;
            items.Add(new DriveItem(id, safe, isFolder, size, modified, export?.ExportType));
        }

        return items;
    }

    private sealed record DriveItem(string Id, string Name, bool IsFolder, long? Size, DateTime? ModifiedAt, string? ExportType);
}
