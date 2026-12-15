namespace NeuRail.Core.Data;

/// <summary>
/// What to search: a document store's search index, narrowed to a folder and file types if given. It names the store
/// and carries no content, so it is cheap to pass between widgets and safe to show; <c>IKnowledgeSearch</c> does the
/// searching.
/// </summary>
/// <param name="Store">The store's name, as in <c>$store:Name</c>.</param>
/// <param name="Folder">A folder or file inside the store, with <c>/</c> separators; empty for the whole store.</param>
/// <param name="FileTypes">File extensions to keep, such as <c>.pdf</c>; empty for all.</param>
public sealed record Knowledge(string Store, string Folder, IReadOnlyList<string> FileTypes)
{
    /// <summary>Returns whether a store path is in this knowledge's folder and file types.</summary>
    /// <param name="path">A file path inside the store.</param>
    /// <returns><see langword="true"/> when the file belongs to this knowledge.</returns>
    public bool Covers(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var inFolder = Folder.Length == 0
            || string.Equals(path, Folder, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase);
        return inFolder && (FileTypes.Count == 0 || FileTypes.Any(type => path.EndsWith(type, StringComparison.OrdinalIgnoreCase)));
    }

    /// <inheritdoc />
    public override string ToString() =>
        "$store:" + Store + (Folder.Length == 0 ? string.Empty : "/" + Folder) + (FileTypes.Count == 0 ? string.Empty : " (" + string.Join(", ", FileTypes) + ")");
}
