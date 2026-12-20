using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Stores;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Adds new files to a document store with Save to Store's rules (R1.40, DEC-043), as one family (R3.3, DEC-094): the
/// files of one save share a name and differ only in extension (<c>renewal-risks.docx</c>, <c>.pdf</c>, <c>.md</c>). A
/// file is never overwritten: when any name of the family is taken, a number is added to all of them
/// (<c>renewal-risks (2).*</c>), or the save stops, as <see cref="ExistingFile"/> says. In a run that isn't final, the
/// family name gets <c>.draft</c> (<c>renewal-risks.draft.md</c>), so a draft never takes a final's name (DEC-089).
/// Shared by Save to Store, Spreadsheet Writer and Document Writer.
/// </summary>
internal static class StoreFileSaver
{
    /// <summary>The most numbered names tried when the file exists and a number is added.</summary>
    public const int MaxNumberedNames = 100;

    /// <summary>The mark a draft's file names carry before their extension.</summary>
    public const string DraftMark = ".draft";

    /// <summary>Adds one file under the first free name.</summary>
    /// <param name="stores">The workspace's stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file's path inside the store, normalized.</param>
    /// <param name="ifExists">What to do when the name is taken.</param>
    /// <param name="content">The file's bytes.</param>
    /// <param name="mode">The run's mode: a draft or plan preview adds <see cref="DraftMark"/> to the name.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The path the file was added at.</returns>
    /// <exception cref="WidgetException">The name is taken and no free one was found, or the store refused the file.</exception>
    public static async Task<string> SaveAsync(
        IDocumentStores stores, string store, string path, ExistingFile ifExists, byte[] content, RunMode mode, CancellationToken cancellationToken)
    {
        var (stem, extension) = Split(path);
        return (await SaveFamilyAsync(stores, store, stem, [(extension, content)], ifExists, mode, cancellationToken))[0];
    }

    /// <summary>Adds the files of one family under the first name free for all of them.</summary>
    /// <param name="stores">The workspace's stores.</param>
    /// <param name="store">The store's name.</param>
    /// <param name="stem">The family's path inside the store, normalized, without an extension.</param>
    /// <param name="files">Each file's extension (with its dot, or empty) and bytes, in the order to add them.</param>
    /// <param name="ifExists">What to do when a name is taken.</param>
    /// <param name="mode">The run's mode: a draft or plan preview adds <see cref="DraftMark"/> to the name.</param>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The paths the files were added at, in the order given.</returns>
    /// <exception cref="WidgetException">A name is taken and no free one was found, or the store refused a file.</exception>
    public static async Task<IReadOnlyList<string>> SaveFamilyAsync(
        IDocumentStores stores, string store, string stem, IReadOnlyList<(string Extension, byte[] Content)> files, ExistingFile ifExists, RunMode mode, CancellationToken cancellationToken)
    {
        var family = mode == RunMode.Final || stem.EndsWith(DraftMark, StringComparison.OrdinalIgnoreCase) ? stem : stem + DraftMark;
        var taken = await TakenNamesAsync(stores, store, family, cancellationToken);
        var chosen = Stems(family).Take(ifExists == ExistingFile.AddNumber ? MaxNumberedNames : 1)
            .FirstOrDefault(candidate => files.All(file => !taken.Contains(candidate + file.Extension)))
            ?? throw new WidgetException(
                $"\"{family + files[0].Extension}\"{(files.Count > 1 ? " or another file of its family" : string.Empty)} already exists in \"{store}\".",
                ifExists == ExistingFile.AddNumber ? "Choose another file name." : "Choose another file name, or set \"If the file exists\" to add a number.");
        var paths = new List<string>(files.Count);
        foreach (var (extension, content) in files)
        {
            using var stream = new MemoryStream(content, writable: false);
            await stores.AddAsync(store, chosen + extension, stream, cancellationToken);
            paths.Add(chosen + extension);
        }

        return paths;
    }

    /// <summary>The names tried in turn: <c>a/b.md</c>, then <c>a/b (2).md</c>, <c>a/b (3).md</c> …</summary>
    /// <param name="path">The path asked for.</param>
    /// <returns>The names, without end.</returns>
    internal static IEnumerable<string> Candidates(string path)
    {
        var (stem, extension) = Split(path);
        return Stems(stem).Select(candidate => candidate + extension);
    }

    /// <summary>A path split into its stem and its extension (with the dot; empty when the name has none).</summary>
    /// <param name="path">The path.</param>
    /// <returns>The stem and the extension.</returns>
    internal static (string Stem, string Extension) Split(string path)
    {
        var slash = path.LastIndexOf('/');
        var dot = path.LastIndexOf('.');
        return dot > slash + 1 ? (path[..dot], path[dot..]) : (path, string.Empty);
    }

    private static IEnumerable<string> Stems(string stem)
    {
        yield return stem;
        for (var number = 2; ; number++)
        {
            yield return $"{stem} ({number})";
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
