using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Loads a file or a folder's files of a document store as documents, through <see cref="IDocumentStores"/> and the
/// parsers; shared by Document Loader and Data Source. Each file is parsed once per content (DEC-092): its parsed text
/// is kept as a <c>sources/&lt;file&gt;--parsed</c> artifact under the file's hash, and reused on later runs and sessions.
/// </summary>
internal static class StoreDocuments
{
    /// <summary>The most files one folder load reads.</summary>
    public const int MaxFolderFiles = 200;

    /// <summary>The version of the parse operation: raise it when the parsers' output changes for the same file.</summary>
    public const int ParseVersion = 1;

    /// <summary>Loads a file, or every readable file of a folder (not its subfolders).</summary>
    /// <param name="stores">The workspace's stores.</param>
    /// <param name="parsers">The parsers.</param>
    /// <param name="artifacts">The widget's artifact store, where parsed files are kept and found again.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file or folder inside the store, normalized; empty for the store's top folder.</param>
    /// <param name="keep">Which files of a folder to load, beyond having a parser.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>One document per file.</returns>
    /// <exception cref="WidgetException">The path isn't offered, a file can't be read, or the folder has no file or too many.</exception>
    public static async Task<IReadOnlyList<Document>> LoadAsync(
        IDocumentStores stores, DocumentParserRegistry parsers, IArtifactStore artifacts, string store, string path, Func<string, bool> keep, CancellationToken cancellationToken)
    {
        var parent = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : string.Empty;
        var item = path.Length == 0 ? null : (await stores.ListAsync(store, parent, cancellationToken)).FirstOrDefault(entry => string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase));
        if (path.Length > 0 && item is null)
        {
            throw new WidgetException($"The store \"{store}\" has no file or folder \"{path}\" that it offers.", "Browse the store on the Document Stores page, and pick a path it lists.");
        }

        if (item is { IsFolder: false })
        {
            var parser = parsers.Find(item.Path) ?? throw new WidgetException(
                $"NeuRail can't read \"{item.Path}\".", $"Pick a file of one of these types: {string.Join(", ", parsers.Extensions)}.");
            return [await ReadAsync(stores, artifacts, store, parser, item.Path, cancellationToken)];
        }

        var files = (await stores.ListAsync(store, path, cancellationToken)).Where(entry => !entry.IsFolder && parsers.Find(entry.Path) is not null && keep(entry.Path)).ToList();
        if (files.Count == 0)
        {
            throw new WidgetException(
                $"The folder \"{(path.Length == 0 ? "/" : path)}\" of \"{store}\" has no file NeuRail can read.",
                $"Add files of these types: {string.Join(", ", parsers.Extensions)}, or allow them in the store's file types.");
        }

        if (files.Count > MaxFolderFiles)
        {
            throw new WidgetException($"The folder has {files.Count} files; one load reads at most {MaxFolderFiles}.", "Pick a smaller folder, or a single file.");
        }

        var documents = new List<Document>(files.Count);
        foreach (var file in files)
        {
            documents.Add(await ReadAsync(stores, artifacts, store, parsers.Find(file.Path)!, file.Path, cancellationToken));
        }

        return documents;
    }

    // Reads a file and finds its parsed text by the file's hash, or parses it and keeps the result.
    private static async Task<Document> ReadAsync(
        IDocumentStores stores, IArtifactStore artifacts, string store, IDocumentParser parser, string path, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await using (var content = await stores.OpenReadAsync(store, path, cancellationToken))
        {
            await content.CopyToAsync(copy, cancellationToken);
        }

        var key = ArtifactKey.Create(
            "parse",
            ParseVersion,
            new JsonObject { ["parser"] = parser.GetType().FullName, ["file"] = path },
            [ArtifactHash.Of(copy.GetBuffer().AsSpan(0, (int)copy.Length))]);
        if (await artifacts.TryGetJsonAsync(key, cancellationToken) is { Content: JsonObject kept }
            && kept["name"]?.GetValue<string>() is { } name && kept["content"]?.GetValue<string>() is { } text)
        {
            return new Document(name, text);
        }

        copy.Position = 0;
        var document = await parser.ParseAsync(copy, path, cancellationToken);
        var parsed = ArtifactDraft.Json(ArtifactFolder.Sources, ArtifactNames.Subject(path, "file"), "parsed", new JsonObject { ["name"] = document.Name, ["content"] = document.Content });
        await artifacts.PutAsync(parsed with { Key = key }, cancellationToken);
        return document;
    }
}
