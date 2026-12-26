using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Data;

/// <summary>
/// Reads a table (R2.10): from a database credential (SQLite or SQL Server), a table by name or a read-only
/// <c>SELECT</c>; or a CSV file or an Excel sheet in a document store. The read itself happens in <see cref="IDataTableSource"/>, which
/// refuses anything but a single read before it reaches the database and caps rows and time.
/// </summary>
[Widget(TypeId, "Data Table", WidgetCategories.Gather, Icon = "TableChart", Keywords = "database, query, csv, excel, xlsx, sqlite, sql server, rows",
    Description = "Reads rows from a database (SQLite, SQL Server), a CSV file or an Excel sheet, as a table with typed columns.")]
[OneOf(nameof(Connection), nameof(Store), nameof(Path), nameof(Sheet),
    Message = "Choose a database or a file in a store, not both.", Recommendation = "Clear the database, or clear the store, the file and the sheet.")]
public sealed class DataTableWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.data-table";

    /// <summary>The longest time a read may be given, in seconds.</summary>
    public const int MaxTimeoutSeconds = 300;

    /// <summary>The rows read, with their typed columns.</summary>
    [Output("Table", Description = "The rows and their typed columns. Link it to Calculate, or to a text input to see it as a Markdown table.")]
    public Output<Table> Table { get; } = new();

    /// <summary>What this widget reads, without the rows (C3): for a Data Map, and Chat's own queries.</summary>
    [Output("Source", Description = "What this table reads, without reading it: link it to a Data Map to describe it, or to Chat to ask about it. Only this table, file, sheet or SELECT can then be read.")]
    public Output<TableSource> Source { get; } = new();

    /// <summary>A database credential; empty to read a file from <see cref="Store"/>.</summary>
    [Property("Database", Description = "A database credential (SQLite or SQL Server). Leave it empty to read a CSV or Excel file from a store.")]
    [RequiredUnless(nameof(Store), nameof(Path), nameof(Sheet),
        Message = "Choose a database, or a CSV or Excel file in a store.", Recommendation = "Pick a database credential, or a store and a file.")]
    public CredentialRef Connection { get; set; }

    /// <summary>The table or view to read whole, with <see cref="Connection"/>.</summary>
    [Property("Table", Editor = Editors.Table, Placeholder = "e.g. Invoices", Description = "A table or view to read. Or write a SELECT below instead.")]
    public string? TableName { get; set; }

    /// <summary>
    /// A read-only statement, with <see cref="Connection"/>. Its <c>{{…}}</c> and <c>$var:</c> fills are bound as
    /// parameters by the engine, never pasted into the text (C4).
    /// </summary>
    [Property("SELECT", MaxLength = DataTableQuery.MaxSqlLength, Placeholder = "e.g. SELECT client, amount FROM Invoices WHERE client = {{item}}",
        Description = "One statement that only reads, starting with SELECT or WITH. {{item}} and $var:Name are sent as parameters, never as text. Anything else is refused before it reaches the database.")]
    public QueryText? Query { get; set; }

    /// <summary>The store holding the file, as <c>$store:Name</c>, when no database is chosen.</summary>
    [Property("Store", Editor = Editors.Store, Placeholder = "e.g. $store:Data", Description = "For a CSV or Excel file: the store that holds it.")]
    public string? Store { get; set; }

    /// <summary>The CSV or .xlsx file inside <see cref="Store"/>.</summary>
    [Property("File", Editor = Editors.Path, Placeholder = "e.g. sales.csv", Description = "For a CSV or Excel (.xlsx) file: its path inside the store. The first line or row names the columns.")]
    public string? Path { get; set; }

    /// <summary>The sheet of an Excel <see cref="Path"/>; empty for the first one.</summary>
    [Property("Sheet", Editor = Editors.Sheet, Placeholder = "e.g. Orders", Description = "For an Excel file: the sheet to read. Empty: the first sheet. Row 1 names the columns; formulas give their last saved value.")]
    public string? Sheet { get; set; }

    /// <summary>The most rows to read.</summary>
    [Property("Row cap", Min = 1, Max = TableLimits.MaxRows, Description = "Reads at most this many rows; the table says when the source had more.")]
    public int MaxRows { get; set; } = 1_000;

    /// <summary>
    /// The workspace ontology the read must stay inside, as <c>$onto:Name</c>: only its confirmed things, details and
    /// links may be read. Empty for no ontology check.
    /// </summary>
    [Property("Ontology", Group = PropertyGroup.Advanced, Editor = Editors.Ontology, Placeholder = "e.g. $onto:Sales",
        Description = "Optional. Reads only the tables, columns and joins this ontology has confirmed; anything else is refused before it reaches the database.")]
    public string? Ontology { get; set; }

    /// <summary>
    /// The source's sensitivity floor (spec §5.5b): no column is labelled below it, so with Confidential every value is
    /// masked in previews, traces and prompts. Public sets no floor.
    /// </summary>
    [Property("Sensitivity floor", Group = PropertyGroup.Advanced,
        Description = "The least sensitive any column of this source can be. Confidential masks every value outside the database; Public sets no floor.")]
    public Sensitivity Floor { get; set; } = Sensitivity.Public;

    /// <summary>The table's name for formulas, such as <c>Invoices</c>; empty for the table's or file's name.</summary>
    [Property("Table name", Group = PropertyGroup.Advanced, Placeholder = "e.g. Invoices",
        Description = "The name Calculate's formulas use, as in Invoices.amount. Empty: the table's or the file's name.")]
    public string? Name { get; set; }

    /// <summary>The longest the read may take, in seconds.</summary>
    [Property("Time limit (seconds)", Group = PropertyGroup.Advanced, Min = 1, Max = MaxTimeoutSeconds)]
    public int TimeoutSeconds { get; set; } = 30;

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        var sheet = !string.IsNullOrWhiteSpace(Sheet);
        var file = sheet || !string.IsNullOrWhiteSpace(Store) || !string.IsNullOrWhiteSpace(Path);
        var table = !string.IsNullOrWhiteSpace(TableName);
        var query = !string.IsNullOrWhiteSpace(Query?.Text);
        if (!Connection.IsEmpty && !file && table == query)
        {
            yield return table
                ? Error("Give a table or a SELECT, not both.", "Clear the table name, or clear the SELECT.", "tableName")
                : ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "Give a table to read, or a SELECT.", "Type a table name such as Invoices, or write a SELECT.").AtPath("tableName");
        }
        else if (Connection.IsEmpty && file)
        {
            if (StoreField.Check(Store, "store") is { } issue)
            {
                yield return issue;
            }
            else if (StoreField.NameOf(Store) is null || StoreField.Normalize(Path).Length == 0)
            {
                yield return ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "A file needs its store and its path.", "Pick the store, then the file inside it.").AtPath(Store is null ? "store" : "path");
            }
            else if (sheet && TableFiles.CanRead(Path) && !SheetPath.IsWorkbook(Path?.Trim()))
            {
                yield return Error("Only an Excel file (.xlsx) has sheets.", "Clear the sheet, or pick an .xlsx file.", "sheet");
            }

            if (table || query)
            {
                yield return Error("A file is read whole: it has no table or SELECT.", "Clear the table name and the SELECT, or choose a database.", table ? "tableName" : "query");
            }
        }

        if (OntologyField.Check(Ontology, "ontology") is { } ontologyIssue)
        {
            yield return ontologyIssue;
        }

        if (!string.IsNullOrWhiteSpace(Name) && !ReferenceNames.IsValid(Name.Trim()))
        {
            yield return Error("The table name is what formulas write, as in Invoices.amount.", ReferenceNames.Rule, "name");
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var path = string.IsNullOrWhiteSpace(Path) ? null : StoreField.Normalize(Path);
        var ontology = OntologyField.NameOf(Ontology);
        Sensitivity? floor = Floor == Sensitivity.Public ? null : Floor;
        var tableSource = Connection.IsEmpty
            ? new TableSource(ReferenceSyntax.Store.Reference(StoreField.NameOf(Store) ?? string.Empty), path is null ? null : SheetPath.Join(path, Sheet), ontology)
            : new TableSource(Connection.Name, string.IsNullOrWhiteSpace(TableName) ? null : TableName.Trim(), ontology)
            {
                // A widget linked to Source reads this statement's result and nothing else of the database (R9.1).
                Query = string.IsNullOrWhiteSpace(TableName) && Query is { IsEmpty: false } ? Query : null,
            };
        context.Set(Source, tableSource with { Floor = floor });

        // Rows only when they are wanted (DEC-067): a widget linked only through Source reads nothing.
        if (!context.IsLinked(Table) && context.IsLinked(Source))
        {
            return;
        }

        var source = context.Services.GetRequiredService<IDataTableSource>();
        var table = await source.ReadAsync(
            new DataTableQuery
            {
                Connection = Connection,
                Store = StoreField.NameOf(Store),
                Path = path,
                Sheet = string.IsNullOrWhiteSpace(Sheet) ? null : Sheet.Trim(),
                Table = string.IsNullOrWhiteSpace(TableName) ? null : TableName.Trim(),
                Sql = string.IsNullOrWhiteSpace(Query?.Text) ? null : Query.Text,
                Parameters = Query?.Parameters ?? new Dictionary<string, object?>(),
                MaxRows = MaxRows,
                Timeout = TimeSpan.FromSeconds(Math.Clamp(TimeoutSeconds, 1, MaxTimeoutSeconds)),
                Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim(),
                Ontology = ontology,
                Floor = floor,
                Report = context.ReportIssue,
            },
            cancellationToken);
        context.Set(Table, table);
        ReportHints(context, table, ontology);

        // The rows read are kept as a record of the run (DEC-092); reuse comes from the step cache, which checks the file.
        var rows = ArtifactDraft.Json(ArtifactFolder.Sources, ArtifactNames.Subject(table.Name, "table"), "table", ArtifactJson.Table(table));
        await context.Artifacts.PutAsync(rows with { Sensitivity = ArtifactJson.Highest(table) ?? floor }, cancellationToken);
    }

    // With no ontology the source tags columns by their names and values (DEC-108), and by what earlier reads of the same
    // table found (DEC-132); the step says which, why and how to change it. Under a Confidential floor every column is masked anyway, so there is nothing to tell apart.
    private void ReportHints(IWidgetContext context, Table table, string? ontology)
    {
        if (ontology is not null || Floor == Sensitivity.Confidential)
        {
            return;
        }

        var hints = SensitivityHints.Suggest(table).ToDictionary(hint => hint.Column, hint => hint.Reason, StringComparer.OrdinalIgnoreCase);
        var tagged = table.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name).ToList();
        if (tagged.Count == 0)
        {
            return;
        }

        var list = string.Join(", ", tagged.Select(column => $"{column} ({(!hints.TryGetValue(column, out var reason) ? "known from this source" : reason == SensitivityHintReason.Name ? "its name" : "its values")})"));
        context.ReportIssue(ValidationIssue.Info(
            IssueCodes.ColumnsTaggedByHints,
            $"{tagged.Count} {(tagged.Count == 1 ? "column was" : "columns were")} tagged Confidential and masked: {list}.",
            "To show a column, press Ontology on this widget and untick Confidential for it, with a reason."));
    }

    private static ValidationIssue Error(string message, string recommendation, string path) =>
        ValidationIssue.Error(IssueCodes.InvalidPropertyValue, message, recommendation).AtPath(path);
}
