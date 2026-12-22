namespace NeuRail.Core.Data;

/// <summary>The files of a document store that NeuRail reads as tables: CSV and TSV files, and Excel workbooks sheet by sheet.</summary>
public static class TableFiles
{
    /// <summary>Their extensions.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".csv", ".tsv", SheetPath.Extension];

    /// <summary>Whether a file is read as a table, by its extension.</summary>
    /// <param name="path">The file's path.</param>
    /// <returns><see langword="true"/> for a table file.</returns>
    public static bool CanRead(string? path) => Extensions.Contains(Path.GetExtension(path?.Trim()), StringComparer.OrdinalIgnoreCase);
}
