using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Makes a spreadsheet of tables, kept in the workspace and linked (R2.14, DEC-099): an Excel workbook with one sheet per table (through
/// <see cref="ISpreadsheetWriter"/>), or a CSV file of one table. Text cells that a spreadsheet app would read as a
/// formula (starting with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return) get a leading <c>'</c>
/// (CSV injection). Save to Store delivers the file to a store.
/// </summary>
[Widget(TypeId, "Spreadsheet", WidgetCategories.Shape, Icon = "GridOn", Keywords = "excel, xlsx, csv, workbook, sheet, export, spreadsheet writer", Version = 2,
    Description = "Makes an Excel workbook (a sheet per table) or a CSV file of tables, kept in the workspace. Link Save to Store to deliver it.")]
public sealed class SpreadsheetWriterWidget : OutputWidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.spreadsheet-writer";

    /// <summary>The largest file it writes, in bytes.</summary>
    public const int MaxFileBytes = 20 * 1024 * 1024;

    /// <summary>The most tables one file holds.</summary>
    public const int MaxTables = 20;

    /// <summary>The tables to save.</summary>
    [Input("Tables", Multiple = true, Required = false, Description = "One or more tables; each becomes a sheet of the workbook, with no model. Or link a Hub and write a Request.")]
    public Input<Table> Tables { get; } = new();

    /// <summary>The spreadsheet, kept in the workspace.</summary>
    [Output("File", Description = "The .xlsx or .csv, kept in the workspace: link Save to Store to deliver it.")]
    public Output<FileLink> File { get; } = new();

    /// <summary>The file format.</summary>
    [Property("Format", Description = "An Excel workbook with a sheet per table, or a CSV file of one table.")]
    public SpreadsheetFormat Format { get; set; } = SpreadsheetFormat.Xlsx;

    /// <summary>The file's name, without a folder; the format's extension is added.</summary>
    [Property("File name", Placeholder = "e.g. summary",
        Description = "The file's name without a folder; .xlsx or .csv is added. Empty: the first table's name.")]
    public string? FileName { get; set; }

    /// <summary>The format's file extension.</summary>
    public string Extension => Format == SpreadsheetFormat.Csv ? ".csv" : ".xlsx";

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        var name = (FileName ?? string.Empty).Trim();
        var dot = name.LastIndexOf('.');
        if (dot > 0 && name[dot..].ToLowerInvariant() is ".xlsx" or ".csv" && !string.Equals(name[dot..], Extension, StringComparison.OrdinalIgnoreCase))
        {
            yield return ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{name}\" doesn't end in {Extension}, the format's extension.",
                    $"Leave the extension out, or change the format.")
                .AtPath("fileName");
        }
    }

    /// <summary>With a Hub: which rows its agent works out for a sheet.</summary>
    [Property("Request", Editor = Editors.MultilineText, MaxLength = 4000, Placeholder = "e.g. One row per department, with its name and the number of people.",
        Description = "With a Hub: which rows to save, as one more sheet. The Hub's agent works them out. Empty: the Hub's Brief.")]
    public string? Request { get; set; }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var linked = context.GetAll(Tables).Where(table => table is not null).ToList();

        // A Hub's agent works out one more sheet (R10.15); linked tables are saved as they are, with no model.
        if (await MakeTableAsync(context, Request, [], linked.Any(table => table.Name == "Answer") ? "Answer_2" : "Answer", cancellationToken) is { } made)
        {
            linked.Add(made);
        }

        if (linked.Count == 0)
        {
            throw new WidgetException("Spreadsheet got no table.", "Link a table, such as Calculate's result, or link a Hub and write a Request.");
        }

        if (linked.Count > MaxTables)
        {
            throw new WidgetException($"Spreadsheet saves at most {MaxTables} tables in a file; {linked.Count} are linked.", "Link fewer tables, or use two Spreadsheets.");
        }

        // The text alone tells whether the file can stay under the cap, before anything is copied or built.
        if (linked.Sum(table => table.Rows.Sum(row => row.Sum(cell => (long)Table.CellText(cell).Length + 3))) > MaxFileBytes)
        {
            throw new WidgetException($"The tables hold more than {MaxFileBytes / (1024 * 1024)} MB of text; Spreadsheet saves at most that.", "Group or filter the rows with Calculate first.");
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
            throw new WidgetException($"The file would be {bytes.Length / (1024 * 1024)} MB; Spreadsheet saves at most {MaxFileBytes / (1024 * 1024)} MB.", "Group or filter the rows with Calculate first.");
        }

        if (context.Run.Mode == RunMode.PlanPreview)
        {
            return; // a plan preview links no file (DEC-089)
        }

        var subject = FileOutputs.Name(FileName, linked[0].Name is { Length: > 0 } first ? first : "table", ".xlsx", ".csv");
        var sensitivity = linked.SelectMany(table => table.Columns).Select(column => (Sensitivity?)column.Sensitivity).Max();
        var file = await FileOutputs.KeepAsync(context, subject, subject, Format == SpreadsheetFormat.Csv ? "csv" : "xlsx", Format == SpreadsheetFormat.Csv ? MediaTypes.Csv : MediaTypes.Xlsx, bytes, sensitivity, cancellationToken);
        context.Set(File, file);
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
        return table.With(columns, rows);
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
