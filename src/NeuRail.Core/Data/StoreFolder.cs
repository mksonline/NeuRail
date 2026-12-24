namespace NeuRail.Core.Data;

/// <summary>
/// A folder of a document store as one table, with a row per file directly in it: <c>photos/</c>, ending in a slash, is how
/// <c>neurail.table</c> and a read's path name it. Its columns are <see cref="Name"/>, <see cref="File"/> and
/// <see cref="Link"/>, all text. Nothing inside a file is read, and subfolders are left out.
/// </summary>
public static class StoreFolder
{
    /// <summary>The file's name without its ending, such as <c>101</c>: what a link to a file matches on.</summary>
    public const string Name = "name";

    /// <summary>The file's name, such as <c>101.jpg</c>.</summary>
    public const string File = "file";

    /// <summary>The file's place, such as <c>$store:HR/photos/101.jpg</c>.</summary>
    public const string Link = "link";

    /// <summary>Whether a table of a store is a folder.</summary>
    /// <param name="table">The table, as <c>neurail.table</c> names it.</param>
    /// <returns><see langword="true"/> when it ends in a slash and isn't a workbook's sheet of such a name.</returns>
    public static bool IsFolder(string? table) =>
        table?.TrimEnd() is { Length: > 0 } text && text[^1] is '/' or '\\' && SheetPath.Split(text).Sheet is null;

    /// <summary>A folder's path as a table names it.</summary>
    /// <param name="path">The path inside the store, in any spelling; empty for the store's top.</param>
    /// <returns>The path with one slash at its end, such as <c>photos/</c>; <c>/</c> for the top.</returns>
    public static string Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Trim().Replace('\\', '/').Trim('/') + "/";
    }
}
