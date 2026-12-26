using NeuRail.Core.References;

namespace NeuRail.Core.Data;

/// <summary>The type of a table column (R2.9). An empty cell is <see langword="null"/> in a column of any type.</summary>
public enum ColumnType
{
    /// <summary>Text: cells are <see cref="string"/>s.</summary>
    Text,

    /// <summary>Numbers: cells are <see cref="decimal"/>s.</summary>
    Number,

    /// <summary>Dates: cells are <see cref="DateTimeOffset"/>s.</summary>
    Date,

    /// <summary>Yes or no: cells are <see cref="bool"/>s.</summary>
    YesNo,
}

/// <summary>A column of a <see cref="Table"/>.</summary>
/// <param name="Name">The column's name, unique in its table (ignoring case).</param>
/// <param name="Type">The type of its cells.</param>
public sealed record TableColumn(string Name, ColumnType Type)
{
    /// <summary>
    /// How sensitive the column's values are (C7, R2.25), so the label travels with the data wherever the table goes;
    /// <see langword="null"/> when no one labelled it, which counts as the source's own label.
    /// </summary>
    public Sensitivity? Sensitivity { get; init; }
}

/// <summary>
/// Rows with a typed schema (R2.9), the value of the <c>table</c> data type. Cells use the types the expression
/// evaluator uses: <see cref="string"/>, <see cref="decimal"/>, <see cref="DateTimeOffset"/>, <see cref="bool"/>, or
/// <see langword="null"/> for an empty cell, so formulas read them as they are. A table is immutable and kept within
/// <see cref="TableLimits"/>.
/// </summary>
public sealed class Table
{
    /// <summary>Creates a table and checks it.</summary>
    /// <param name="name">The table's name, such as <c>Invoices</c>; formulas refer to its columns as <c>Invoices.amount</c>.</param>
    /// <param name="columns">The columns, each name once (ignoring case).</param>
    /// <param name="rows">The rows, each with one cell per column, of the column's type or <see langword="null"/>.</param>
    /// <param name="sources">
    /// Optional: where each cell came from, as a <see cref="Citation"/> per cell (or <see langword="null"/>), with the
    /// same shape as <paramref name="rows"/>. Extract uses it to cite the line a value came from.
    /// </param>
    /// <exception cref="ArgumentException">The table breaks a rule above or a limit in <see cref="TableLimits"/>; the message says which.</exception>
    public Table(
        string name,
        IReadOnlyList<TableColumn> columns,
        IReadOnlyList<IReadOnlyList<object?>> rows,
        IReadOnlyList<IReadOnlyList<Citation?>>? sources = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrWhiteSpace(name) || name.Length > TableLimits.MaxNameLength)
        {
            throw new ArgumentException($"A table needs a name of 1 to {TableLimits.MaxNameLength} characters.", nameof(name));
        }

        if (columns.Count > TableLimits.MaxColumns)
        {
            throw new ArgumentException($"A table has at most {TableLimits.MaxColumns} columns.", nameof(columns));
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in columns)
        {
            if (column is null || string.IsNullOrWhiteSpace(column.Name) || column.Name.Length > TableLimits.MaxNameLength || !Enum.IsDefined(column.Type))
            {
                throw new ArgumentException($"Each column needs a name of 1 to {TableLimits.MaxNameLength} characters and a type.", nameof(columns));
            }

            if (!names.Add(column.Name))
            {
                throw new ArgumentException($"Two columns are named \"{column.Name}\".", nameof(columns));
            }
        }

        if (rows.Count > TableLimits.MaxRows)
        {
            throw new ArgumentException($"A table has at most {TableLimits.MaxRows} rows.", nameof(rows));
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r] ?? throw new ArgumentException($"Row {r + 1} is missing.", nameof(rows));
            if (row.Count != columns.Count)
            {
                throw new ArgumentException($"Row {r + 1} has {row.Count} cells; the table has {columns.Count} columns.", nameof(rows));
            }

            for (var c = 0; c < row.Count; c++)
            {
                if (!Fits(row[c], columns[c].Type))
                {
                    throw new ArgumentException($"Row {r + 1}, column \"{columns[c].Name}\" holds a value that isn't {Describe(columns[c].Type)}.", nameof(rows));
                }

                if (row[c] is string text && text.Length > TableLimits.MaxCellLength)
                {
                    throw new ArgumentException($"Row {r + 1}, column \"{columns[c].Name}\" is longer than {TableLimits.MaxCellLength} characters.", nameof(rows));
                }
            }
        }

        if (sources is not null && (sources.Count != rows.Count || sources.Where((row, r) => row is null || row.Count != columns.Count).Any()))
        {
            throw new ArgumentException("Sources need one entry per cell, in the shape of the rows.", nameof(sources));
        }

        Name = name;
        Columns = [.. columns];
        Rows = [.. rows.Select(row => (IReadOnlyList<object?>)[.. row])];
        Sources = sources is null ? null : [.. sources.Select(row => (IReadOnlyList<Citation?>)[.. row])];
    }

    /// <summary>The table's name.</summary>
    public string Name { get; }

    /// <summary>The columns, in order.</summary>
    public IReadOnlyList<TableColumn> Columns { get; }

    /// <summary>The rows, each with one cell per column.</summary>
    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; }

    /// <summary>Where each cell came from, in the shape of <see cref="Rows"/>; <see langword="null"/> when not known.</summary>
    public IReadOnlyList<IReadOnlyList<Citation?>>? Sources { get; }

    /// <summary>Whether the source had more rows than were read (a row cap was reached).</summary>
    public bool Truncated { get; init; }

    /// <summary>
    /// How many rows the source had, when the read that reached its cap went on to count them (R9.3);
    /// <see langword="null"/> when nothing was cut, or when the rows weren't counted to their end.
    /// </summary>
    public long? TotalRows { get; init; }

    /// <summary>
    /// What a cut read holds of its source, in words, for an answer, a note or a trace (R9.3): <c>200 of 5,000 rows</c>,
    /// or <c>the first 200 rows</c> when the source's rows weren't counted; <see langword="null"/> when nothing was cut.
    /// </summary>
    public string? Cut => !Truncated ? null
        : TotalRows is { } total && total > Rows.Count ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Rows.Count:N0} of {total:N0} rows")
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the first {Rows.Count:N0} rows");

    /// <summary>
    /// This table with other columns, rows or sources: the same name, and the same word on what its read left out
    /// (<see cref="Truncated"/>, <see cref="TotalRows"/>). For a reader or a widget that relabels or drops columns or cells, so that nothing the
    /// read said about the table is lost on the way.
    /// </summary>
    /// <param name="columns">The columns.</param>
    /// <param name="rows">The rows, each with one cell per column.</param>
    /// <param name="sources">Where each cell came from, in the shape of <paramref name="rows"/>; <see langword="null"/> when not known.</param>
    /// <returns>The new table.</returns>
    /// <exception cref="ArgumentException">The table breaks a rule of the constructor.</exception>
    public Table With(IReadOnlyList<TableColumn> columns, IReadOnlyList<IReadOnlyList<object?>> rows, IReadOnlyList<IReadOnlyList<Citation?>>? sources = null) =>
        new(Name, columns, rows, sources) { Truncated = Truncated, TotalRows = TotalRows };

    /// <summary>Finds a column by name, ignoring case.</summary>
    /// <param name="column">The column's name.</param>
    /// <returns>Its index, or -1 when the table has no such column.</returns>
    public int IndexOf(string column)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i].Name, column, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The column type that holds a value as it is, or <see langword="null"/> for an empty value or one no column type holds.</summary>
    /// <param name="value">A value.</param>
    /// <returns>The type.</returns>
    public static ColumnType? TypeOf(object? value) => value switch
    {
        string => ColumnType.Text,
        decimal => ColumnType.Number,
        DateTimeOffset => ColumnType.Date,
        bool => ColumnType.YesNo,
        _ => null,
    };

    /// <summary>
    /// Writes a cell as the table's text form does: a date at midnight UTC as <c>yyyy-MM-dd</c>, yes/no for a
    /// <see cref="bool"/>, numbers in the invariant culture; empty for <see langword="null"/>. Widgets use it for join and
    /// group keys, so a key reads as it does in the Step Inspector.
    /// </summary>
    /// <param name="value">The cell.</param>
    /// <returns>The cell as text.</returns>
    public static string CellText(object? value) => TableToTextConverter.ToText(value);

    /// <summary>Whether a column of a type can hold a value: <see langword="null"/>, or a value of the type's .NET type.</summary>
    /// <param name="value">The value.</param>
    /// <param name="type">The column type.</param>
    /// <returns><see langword="true"/> when it fits.</returns>
    public static bool Fits(object? value, ColumnType type) => value is null || TypeOf(value) == type;

    /// <summary>A valid table name made from any text, such as a file name: letters, digits and <c>_</c>, starting with a letter.</summary>
    /// <param name="text">The text, such as <c>sales 2026.csv</c>.</param>
    /// <returns>The name, such as <c>sales_2026</c>; <c>Table</c> when nothing usable is left.</returns>
    public static string NameFrom(string? text)
    {
        var stem = (text ?? string.Empty).Trim();
        var dot = stem.LastIndexOf('.');
        stem = dot > 0 ? stem[..dot] : stem;
        var name = new string([.. stem.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_')]).Trim('_');
        name = name.Length > 0 && char.IsAsciiLetter(name[0]) ? name : "T_" + name;
        name = name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength] : name;
        return ReferenceNames.IsValid(name) && name != "T_" ? name : "Table";
    }

    private static string Describe(ColumnType type) => type switch
    {
        ColumnType.Number => "a number",
        ColumnType.Date => "a date",
        ColumnType.YesNo => "yes or no",
        _ => "text",
    };
}
