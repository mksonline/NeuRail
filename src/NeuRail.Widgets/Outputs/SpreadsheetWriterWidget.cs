using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Saves tables as a spreadsheet in a document store (R2.14): an Excel workbook with one sheet per table (through
/// <see cref="ISpreadsheetWriter"/>), or a CSV file of one table. Text cells that a spreadsheet app would read as a
/// formula (starting with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return) get a leading <c>'</c>
/// (CSV injection). The file is added with Save to Store's rules: never overwritten.
/// </summary>
[Widget(TypeId, "Spreadsheet Writer", "Outputs", Icon = "GridOn",
    Description = "Saves tables as an Excel workbook (a sheet per table) or a CSV file in a document store. It never overwrites a file.")]
public sealed class SpreadsheetWriterWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.spreadsheet-writer";

    /// <summary>The largest file it writes, in bytes.</summary>
    public const int MaxFileBytes = 20 * 1024 * 1024;

    /// <summary>The most tables one file holds.</summary>
    public const int MaxTables = 20;

    /// <summary>The tables to save.</summary>
    [Input("Tables", Multiple = true, Description = "One or more tables; each becomes a sheet of the workbook.")]
    public Input<Table> Tables { get; } = new();

    /// <summary>The added file's path inside the store.</summary>
    [Output("Path", Description = "The path of the file that was added, inside the store.")]
    public Output<string> SavedPath { get; } = new();

    /// <summary>The file format.</summary>
    [Property("Format", Description = "An Excel workbook with a sheet per table, or a CSV file of one table.")]
    public SpreadsheetFormat Format { get; set; } = SpreadsheetFormat.Xlsx;

    /// <summary>The document store, as <c>$store:Name</c>.</summary>
    [Property("Store", Required = true, Editor = Editors.Store, Placeholder = "e.g. $store:Reports")]
    public string Store { get; set; } = string.Empty;

    /// <summary>The new file's path inside <see cref="Store"/>; the format's extension is added when it has none.</summary>
    [Property("Path", Required = true, Editor = Editors.Path, Placeholder = "e.g. summary.xlsx",
        Description = "The new file's path inside the store. Without an extension, .xlsx or .csv is added.")]
    public string Path { get; set; } = string.Empty;

    /// <summary>What to do when the file exists.</summary>
    [Property("If the file exists", Description = "A file is never overwritten: add a number to the name, or stop with an error.")]
    public ExistingFile IfExists { get; set; } = ExistingFile.AddNumber;

    /// <summary>The format's file extension.</summary>
    public string Extension => Format == SpreadsheetFormat.Csv ? ".csv" : ".xlsx";

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (StoreField.Check(Store, "store") is { } issue)
        {
            yield return issue;
        }

        var name = StoreField.Normalize(Path);
        var dot = name.LastIndexOf('.');
        if (dot > name.LastIndexOf('/') + 1 && !string.Equals(name[dot..], Extension, StringComparison.OrdinalIgnoreCase))
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{name}\" doesn't end in {Extension}, the format's extension.",
                    $"End the path in {Extension}, leave the extension out, or change the format.")
                .AtPath("path");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var linked = context.GetAll(Tables).Where(table => table is not null).ToList();
        if (linked.Count == 0)
        {
            throw new WidgetException("Spreadsheet Writer got no table.", "Link a table, such as Calculate's result.");
        }

        if (linked.Count > MaxTables)
        {
            throw new WidgetException($"Spreadsheet Writer saves at most {MaxTables} tables in a file; {linked.Count} are linked.", "Link fewer tables, or use two Spreadsheet Writers.");
        }

        // The text alone tells whether the file can stay under the cap, before anything is copied or built.
        if (linked.Sum(table => table.Rows.Sum(row => row.Sum(cell => (long)Table.CellText(cell).Length + 3))) > MaxFileBytes)
        {
            throw new WidgetException($"The tables hold more than {MaxFileBytes / (1024 * 1024)} MB of text; Spreadsheet Writer saves at most that.", "Group or filter the rows with Calculate first.");
        }

        var tables = linked.Select(Defuse).ToList();

        if (Format == SpreadsheetFormat.Csv && tables.Count > 1)
        {
            throw new WidgetException($"A CSV file holds one table; {tables.Count} are linked.", "Choose the Excel format for a sheet per table, or link one table.");
        }

        byte[] bytes;
        if (Format == SpreadsheetFormat.Csv)
        {
            bytes = Csv(tables[0]);
        }
        else
        {
            using var output = new MemoryStream();
            await context.Services.GetRequiredService<ISpreadsheetWriter>().WriteXlsxAsync(tables, output, cancellationToken);
            bytes = output.ToArray();
        }

        if (bytes.Length > MaxFileBytes)
        {
            throw new WidgetException($"The file would be {bytes.Length / (1024 * 1024)} MB; Spreadsheet Writer saves at most {MaxFileBytes / (1024 * 1024)} MB.", "Group or filter the rows with Calculate first.");
        }

        var path = StoreField.Normalize(Path);
        path = path.LastIndexOf('.') > path.LastIndexOf('/') + 1 ? path : path + Extension;
        var stores = context.Services.GetRequiredService<IDocumentStores>();
        context.Set(SavedPath, await StoreFileSaver.SaveAsync(stores, StoreField.NameOf(Store)!, path, IfExists, bytes, context.Run.Mode, cancellationToken));
    }

    /// <summary>
    /// A text cell a spreadsheet app can't read as a formula: one that starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>,
    /// a tab or a carriage return gets a leading <c>'</c> (OWASP CSV injection). Numbers, dates and yes/no aren't text, so
    /// a negative number stays a number.
    /// </summary>
    /// <param name="text">The cell's text.</param>
    /// <returns>The text, escaped when needed.</returns>
    internal static string Escape(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    // The table with its column names and text cells escaped; a cell at the length limit loses its last character to the '.
    private static Table Defuse(Table table)
    {
        static string Fit(string text, int max) => text.Length > max ? text[..max] : text;
        // Escaped names stay escaped: one that clashes after escaping or cutting gets a number, never its raw text back.
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var columns = new List<TableColumn>(table.Columns.Count);
        foreach (var column in table.Columns)
        {
            var name = Fit(Escape(column.Name), TableLimits.MaxNameLength);
            for (var number = 2; !taken.Add(name); number++)
            {
                var suffix = $" ({number})";
                name = Fit(Escape(column.Name), TableLimits.MaxNameLength - suffix.Length) + suffix;
            }

            // A Confidential column's values are masked, as wherever a table leaves the run (DEC-079), so they become text.
            columns.Add(column with { Name = name, Type = column.Sensitivity == Sensitivity.Confidential ? ColumnType.Text : column.Type });
        }

        var rows = table.Rows.Select(row => (IReadOnlyList<object?>)[.. row.Select((cell, i) =>
                table.Columns[i].Sensitivity == Sensitivity.Confidential ? (SensitivityHints.CellText(table.Columns[i], cell) is { Length: > 0 } masked ? masked : null)
                : cell is string text ? Fit(Escape(text), TableLimits.MaxCellLength) : cell)])
            .ToList();
        return new Table(table.Name, columns, rows) { Truncated = table.Truncated };
    }

    // RFC 4180: CRLF line ends and every field in quotes, so a ; (the list separator Excel uses in many locales) can't
    // start a new, unescaped cell; UTF-8 with a byte-order mark so Excel reads it.
    private static byte[] Csv(Table table)
    {
        var text = new StringBuilder();
        text.AppendJoin(',', table.Columns.Select(column => Field(column.Name))).Append("\r\n");
        foreach (var row in table.Rows)
        {
            text.AppendJoin(',', row.Select(cell => Field(Table.CellText(cell)))).Append("\r\n");
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Field(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}

/// <summary>The file Spreadsheet Writer makes.</summary>
public enum SpreadsheetFormat
{
    /// <summary>An Excel workbook (.xlsx), one sheet per table.</summary>
    Xlsx,

    /// <summary>A CSV file (.csv) of one table.</summary>
    Csv,
}
