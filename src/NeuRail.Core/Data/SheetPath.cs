namespace NeuRail.Core.Data;

/// <summary>
/// One sheet of an Excel workbook in a document store, written as one path: <c>book.xlsx#Orders</c>. It is how
/// <c>neurail.table</c> and <see cref="TableSource.Table"/> name a sheet (DEC-129).
/// </summary>
public static class SheetPath
{
    /// <summary>The extension of a workbook with sheets.</summary>
    public const string Extension = ".xlsx";

    private const string Mark = Extension + "#";

    /// <summary>Writes a file and its sheet as one path.</summary>
    /// <param name="path">The file's path in its store.</param>
    /// <param name="sheet">The sheet; empty for the file alone.</param>
    /// <returns>The path, such as <c>book.xlsx#Orders</c>.</returns>
    public static string Join(string path, string? sheet)
    {
        ArgumentNullException.ThrowIfNull(path);
        return string.IsNullOrWhiteSpace(sheet) ? path : $"{path}#{sheet.Trim()}";
    }

    /// <summary>Splits a path into the file and its sheet, at the first <c>.xlsx#</c>: a sheet's name may hold a <c>#</c> too.</summary>
    /// <param name="table">The path, as <see cref="Join"/> writes it.</param>
    /// <returns>The file, and the sheet or <see langword="null"/> when the path names none.</returns>
    public static (string Path, string? Sheet) Split(string table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var at = table.IndexOf(Mark, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? (table, null) : (table[..(at + Extension.Length)], table[(at + Mark.Length)..] is { Length: > 0 } sheet ? sheet : null);
    }

    /// <summary>Whether a file is a workbook with sheets.</summary>
    /// <param name="path">The file's path.</param>
    /// <returns><see langword="true"/> for an <c>.xlsx</c> file.</returns>
    public static bool IsWorkbook(string? path) => path?.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) == true;
}
