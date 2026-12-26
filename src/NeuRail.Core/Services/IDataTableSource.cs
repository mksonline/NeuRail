using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>
/// Reads tables from databases, CSV files and Excel sheets (R2.10), so the Data Table widget gets rows without I/O of its own. Widgets
/// reach it through <see cref="IWidgetContext.Services"/>. Reads are scoped to the run's workspace, read-only, capped in
/// rows and time, and a statement that isn't a single read is refused before it reaches a database.
/// </summary>
public interface IDataTableSource
{
    /// <summary>Reads a table.</summary>
    /// <param name="query">What to read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The rows, typed, at most <see cref="DataTableQuery.MaxRows"/>; <see cref="Table.Truncated"/> when the source had more, with <see cref="Table.TotalRows"/> when it counted them.</returns>
    /// <exception cref="WidgetException">The connection or file doesn't exist, the statement is refused, or the read failed or took too long.</exception>
    Task<Table> ReadAsync(DataTableQuery query, CancellationToken cancellationToken);
}

/// <summary>What <see cref="IDataTableSource"/> reads: a database credential with a table or a <c>SELECT</c>, or a CSV file, an Excel sheet or a folder's files in a store.</summary>
public sealed record DataTableQuery
{
    /// <summary>The longest statement, in characters.</summary>
    public const int MaxSqlLength = 20_000;

    /// <summary>A database credential; empty when reading a file.</summary>
    public CredentialRef Connection { get; init; }

    /// <summary>The store holding the file, by name, when <see cref="Connection"/> is empty.</summary>
    public string? Store { get; init; }

    /// <summary>The CSV or .xlsx file inside <see cref="Store"/>, or a folder of it, ending in a slash (<see cref="StoreFolder"/>).</summary>
    public string? Path { get; init; }

    /// <summary>The sheet of an .xlsx file, by name in any case; empty for the first one.</summary>
    public string? Sheet { get; init; }

    /// <summary>A table (or view) to read whole; the alternative to <see cref="Sql"/>.</summary>
    public string? Table { get; init; }

    /// <summary>One read-only statement, starting with <c>SELECT</c> or <c>WITH</c>; the alternative to <see cref="Table"/>.</summary>
    public string? Sql { get; init; }

    /// <summary>Values for named parameters in <see cref="Sql"/>, such as <c>@client</c>; bound by NeuRail, never pasted into the text.</summary>
    public IReadOnlyDictionary<string, object?> Parameters { get; init; } = new Dictionary<string, object?>();

    /// <summary>The most rows to read, from 1 to <see cref="TableLimits.MaxRows"/>.</summary>
    public int MaxRows { get; init; } = 1_000;

    /// <summary>The longest the read may take.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The name of the table read; when empty, the table's or file's name.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// The workspace ontology the statement must stay inside, by name without <c>$onto:</c>; when set, the read is
    /// refused unless every table, column and join is a confirmed thing, detail or link of it (FCH7407, FCH7408).
    /// </summary>
    public string? Ontology { get; init; }

    /// <summary>
    /// The thing of <see cref="Ontology"/> this read of a whole table or file is for, when several live on it: only its
    /// confirmed details are read, and for a thing made from a column, each of its non-empty values once.
    /// <see langword="null"/> reads the confirmed details of every thing there. Refused with <see cref="Sql"/>, or
    /// without an ontology.
    /// </summary>
    public string? Thing { get; init; }

    /// <summary>
    /// Gets the source's floor (spec §5.5b): no column is labelled below it, so its values are masked as the label says.
    /// <see langword="null"/> when the source has none.
    /// </summary>
    public Sensitivity? Floor { get; init; }

    /// <summary>
    /// Whether a read with no <see cref="Ontology"/> tags a column Confidential when its name or the values read
    /// suggest so (<see cref="SensitivityHints.Suggest"/>, DEC-108). On by default, so a table is never unlabelled
    /// because nobody attached an ontology. Off only for a reader that labels the columns itself from an ontology it
    /// holds, such as the ontology sample check: there a hint would stand in the way of the ontology's own label.
    /// </summary>
    public bool TagByHints { get; init; } = true;

    /// <summary>
    /// Whether a run may answer this read with the rows the same read gave earlier in the run (R10.18, DEC-175), so the
    /// widgets that work from one Hub see the same rows. Off by default: a read then reaches its source every time, as
    /// a Data Table's does after a step that changed the data.
    /// </summary>
    public bool ShareInRun { get; init; }

    /// <summary>
    /// Told what a read left out that its rows don't show, such as a workbook's cells with no saved value (FCH6014);
    /// <see langword="null"/> when nobody asks. An issue names places, never values.
    /// </summary>
    public Action<ValidationIssue>? Report { get; init; }
}
