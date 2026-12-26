using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Parsers;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// The one reader of table files in document stores (DEC-129): CSV and TSV files, the sheets of Excel workbooks, and a
/// folder as a list of its files (<see cref="StoreFolder"/>).
/// Data Table and the ontology draft both read through it, so a draft names the columns a read returns.
/// </summary>
/// <param name="files">Reads store files, up to the store file limit.</param>
internal sealed class TableFileReader(StoreFileReader files)
{
    /// <summary>What to do about a <see cref="TableFile.Problem"/>.</summary>
    public const string HeaderAdvice = "Give each column one name in row 1, with the rows right below: no title above, no merged cells and no second header row.";

    /// <summary>The most sheets of a workbook that is read: a made-up file can list one part any number of times.</summary>
    public const int MaxSheets = 200;

    // The sheets named when one isn't found, and the longest name shown: Excel allows 31 characters, a made-up file more.
    private const int MaxListed = 20;
    private const int MaxListedName = 40;

    /// <summary>Reads the fields that name a table in a store: a CSV file or a workbook, or a folder, whose path ends in a slash.</summary>
    /// <param name="store">The store, as <c>$store:Name</c> or its plain name.</param>
    /// <param name="path">The path in it.</param>
    /// <returns>The store's name and the path; a folder's still ends in a slash.</returns>
    /// <exception cref="WidgetException">A field is empty, or the file is of another type.</exception>
    public static (string Store, string Path) Locate(string? store, string? path)
    {
        var name = ReferenceSyntax.Store.HasReferences(store ?? string.Empty) ? ReferenceSyntax.Store.ReferencedNames(store!).FirstOrDefault() : store?.Trim();
        return StoreFolder.IsFolder(path) && !string.IsNullOrEmpty(name) ? (name, StoreFolder.Of(path!)) : StoreFileReader.Locate(store, path, TableFiles.Extensions, "a CSV or .xlsx file");
    }

    /// <summary>Reads a CSV file, one sheet of a workbook with its header checked, or a folder's list of files.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store, or the folder, ending in a slash.</param>
    /// <param name="sheet">The sheet's name, in any case; empty for the first sheet.</param>
    /// <param name="maxRows">The most rows under the header.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The table file.</returns>
    /// <exception cref="WidgetException">The file or sheet doesn't exist, is empty, is over the limit or can't be read.</exception>
    public async Task<TableFile> ReadAsync(string store, string path, string? sheet, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        CheckName(path);
        if (StoreFolder.IsFolder(path))
        {
            return await FolderAsync(store, path, maxRows, cancellationToken).ConfigureAwait(false);
        }

        if (SheetPath.IsWorkbook(path))
        {
            return await WorkbookAsync(store, path, (workbook, token) => Named(workbook, path, sheet, maxRows, token), cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(sheet))
        {
            throw new WidgetException($"\"{path}\" is a CSV file, so it has no sheets.", "Clear the sheet, or pick an .xlsx file.");
        }

        return await CsvAsync(store, path, maxRows, cancellationToken).ConfigureAwait(false)
            ?? throw new WidgetException($"\"{path}\" has no rows.", "Pick a CSV file whose first line names the columns.");
    }

    /// <summary>Samples every table in a file, to draft from: the CSV file, or each sheet that holds something, with no header checked.</summary>
    /// <param name="store">The store's name.</param>
    /// <param name="path">The file inside the store.</param>
    /// <param name="maxRows">The most rows of each.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The tables, in the workbook's order.</returns>
    /// <exception cref="WidgetException">The file doesn't exist, is over the limit or can't be read.</exception>
    public async Task<IReadOnlyList<TableFile>> ReadAllAsync(string store, string path, int maxRows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        CheckName(path);
        if (SheetPath.IsWorkbook(path))
        {
            return await WorkbookAsync(store, path, (workbook, token) =>
            {
                var sheets = Sheets(workbook, path);
                var reader = sheets.Count == 0 ? null : new SheetReader(workbook.WorkbookPart!, token);
                return sheets.Select(sheet => reader!.Read(sheet.Part, path, sheet.Name, maxRows, check: false, token)).OfType<TableFile>().ToList();
            }, cancellationToken).ConfigureAwait(false);
        }

        return await CsvAsync(store, path, maxRows, cancellationToken).ConfigureAwait(false) is { } file ? [file] : [];
    }

    private async Task<T> WorkbookAsync<T>(string store, string path, Func<SpreadsheetDocument, CancellationToken, T> read, CancellationToken cancellationToken)
    {
        using var content = await files.ReadAsync(store, path, cancellationToken).ConfigureAwait(false);
        return await OfficePackage.ReadAsync(content, path, "Excel", stream => SpreadsheetDocument.Open(stream, false, OfficePackage.Settings), read, cancellationToken).ConfigureAwait(false);
    }

    private static TableFile Named(SpreadsheetDocument workbook, string path, string? sheet, int maxRows, CancellationToken cancellationToken)
    {
        var sheets = Sheets(workbook, path);
        if (sheets.Count == 0)
        {
            throw new WidgetException($"\"{path}\" has no sheets with cells.", "Pick a workbook with a table in it.");
        }

        var wanted = sheet?.Trim() ?? string.Empty;
        var (name, part) = wanted.Length == 0 ? sheets[0] : sheets.FirstOrDefault(each => string.Equals(each.Name.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        if (part is null)
        {
            var names = sheets.Take(MaxListed).Select(each => Shown(each.Name));
            throw new WidgetException($"\"{path}\" has no sheet named \"{wanted}\".", $"It has: {string.Join(", ", names)}{(sheets.Count > MaxListed ? $" and {sheets.Count - MaxListed} more" : string.Empty)}.");
        }

        return new SheetReader(workbook.WorkbookPart!, cancellationToken).Read(part, path, name, maxRows, check: true, cancellationToken)
            ?? throw new WidgetException($"The sheet \"{Shown(name)}\" of \"{path}\" is empty.", "Pick another sheet, or put the column names in row 1 and the rows below.");
    }

    /// <summary>A sheet's name as a message shows it.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The name, cut when it is longer than Excel allows.</returns>
    public static string Shown(string name) => name.Length > MaxListedName ? name[..MaxListedName] + "…" : name;

    // A file's key must never read as another file's sheet, which may be confirmed when the file isn't.
    private static void CheckName(string path)
    {
        if (SheetPath.Split(path).Sheet is not null)
        {
            throw new WidgetException($"NeuRail can't read \"{path}\" as a table: its name holds .xlsx#.", "Rename the file.");
        }
    }

    // The worksheets in the workbook's order, hidden ones too: hiding a sheet doesn't protect it. Chart sheets hold no cells.
    private static List<(string Name, WorksheetPart Part)> Sheets(SpreadsheetDocument workbook, string path)
    {
        var all = (workbook.WorkbookPart?.Workbook?.Sheets?.Elements<Sheet>() ?? []).Take(MaxSheets + 1).ToList();
        if (all.Count > MaxSheets)
        {
            throw new WidgetException($"\"{path}\" has more than {MaxSheets} sheets.", "Save the sheets you need as a smaller workbook.");
        }

        return [.. all
            .Select(sheet => (sheet.Name?.Value ?? "Sheet", Part: sheet.Id?.Value is { } id ? workbook.WorkbookPart!.GetPartById(id) as WorksheetPart : null))
            .Where(sheet => sheet.Part is not null)
            .Select(sheet => (sheet.Item1, sheet.Part!))];
    }

    // Text throughout: 007.jpg belongs to 007, not to 7.
    private async Task<TableFile> FolderAsync(string store, string path, int maxRows, CancellationToken cancellationToken)
    {
        var (items, isCut) = await files.ListAsync(store, path.Trim('/'), cancellationToken).ConfigureAwait(false);
        return new TableFile(path, path, [StoreFolder.Name, StoreFolder.File, StoreFolder.Link], [.. items.Take(maxRows).Select(Row)])
        {
            Hints = [ColumnType.Text, ColumnType.Text, ColumnType.Text],
            Truncated = isCut || items.Count > maxRows,
            TotalRows = isCut ? null : items.Count,
        };

        object?[] Row(StoreItem item)
        {
            var file = item.Path[(item.Path.LastIndexOf('/') + 1)..];
            return [Path.GetFileNameWithoutExtension(file), file, $"{ReferenceSyntax.Store.Reference(store)}/{item.Path}"];
        }
    }

    private async Task<TableFile?> CsvAsync(string store, string path, int maxRows, CancellationToken cancellationToken)
    {
        var raw = await files.ReadTextAsync(store, path, cancellationToken).ConfigureAwait(false);
        var separator = string.Equals(Path.GetExtension(path), ".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : CsvDocumentParser.DetectSeparator(raw);

        // The header, the rows kept and one more, to know whether the file had more.
        var rows = CsvDocumentParser.Parse(raw, separator, ParserLimits.MaxCharacters, maxRows + 2);
        var isCut = rows.Count - 1 > maxRows;
        return rows.Count == 0 ? null : new TableFile(path, path, rows[0], [.. rows.Skip(1).Take(maxRows).Select(row => row.Cast<object?>().ToArray())])
        {
            Truncated = isCut,

            // The text is in memory whole, so the rows past the cap are counted, not kept (R9.3).
            TotalRows = isCut ? CsvDocumentParser.CountRows(raw, separator) - 1 : null,
        };
    }
}
