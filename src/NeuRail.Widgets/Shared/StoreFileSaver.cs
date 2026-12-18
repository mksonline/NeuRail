using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Stores;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Adds a new file to a document store with Save to Store's rules (R1.40, DEC-043): a file is never overwritten; when
/// the name is taken, a number is added to it, or the save stops, as <see cref="ExistingFile"/> says. Shared by Save to
/// Store and Spreadsheet Writer.
/// </summary>
internal static class StoreFileSaver
{
    /// <summary>The most numbered names tried when the file exists and a number is added.</summary>
    public const int MaxNumberedNames = 100;

    /// <summary>Adds the file under the first free name.</summary>
    /// <param name="stores">The workspace's stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path inside the store, normalized.</param>
    /// <param name="ifExists">What to do when the name is taken.</param>
    /// <param name="content">The file's bytes.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The path the file was added at.</returns>
    /// <exception cref="WidgetException">The name is taken and no free one was found, or the store refused the file.</exception>
    public static async Task<string> SaveAsync(
        IDocumentStores stores, string store, string path, ExistingFile ifExists, byte[] content, CancellationToken cancellationToken)
    {
        var taken = await TakenNamesAsync(stores, store, path, cancellationToken);
        var chosen = Candidates(path).Take(ifExists == ExistingFile.AddNumber ? MaxNumberedNames : 1).FirstOrDefault(candidate => !taken.Contains(candidate))
            ?? throw new WidgetException(
                $"\"{path}\" already exists in \"{store}\".",
                ifExists == ExistingFile.AddNumber ? "Choose another file name." : "Choose another file name, or set \"If the file exists\" to add a number.");
        using var stream = new MemoryStream(content, writable: false);
        await stores.AddAsync(store, chosen, stream, cancellationToken);
        return chosen;
    }

    /// <summary>The names tried in turn: <c>a/b.md</c>, then <c>a/b (2).md</c>, <c>a/b (3).md</c> …</summary>
    /// <param name="path">The path asked for.</param>
    /// <returns>The names, without end.</returns>
    internal static IEnumerable<string> Candidates(string path)
    {
        yield return path;
        var slash = path.LastIndexOf('/');
        var name = path[(slash + 1)..];
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name[..dot], name[dot..]) : (name, string.Empty);
        for (var number = 2; ; number++)
        {
            yield return $"{path[..(slash + 1)]}{stem} ({number}){extension}";
        }
    }

    // The names already in the target folder; folders the store doesn't list count as empty.
    private static async Task<HashSet<string>> TakenNamesAsync(IDocumentStores stores, string store, string path, CancellationToken cancellationToken)
    {
        var folder = path.Contains('/', StringComparison.Ordinal) ? path[..path.LastIndexOf('/')] : string.Empty;
        try
        {
            return [.. (await stores.ListAsync(store, folder, cancellationToken)).Select(item => item.Path)];
        }
        catch (WidgetException) when (folder.Length > 0)
        {
            return [];
        }
    }
}
