using NeuRail.Core.Data;

namespace NeuRail.Infrastructure.Tables;

/// <summary>A store file, or one sheet of it, as a header and rows: what Data Table and the ontology draft both read.</summary>
/// <param name="Key">How <c>neurail.table</c> names it: the file's path, with the sheet's real name for a workbook (<see cref="SheetPath"/>).</param>
/// <param name="Name">What the table is called: the file, or the sheet.</param>
/// <param name="Header">The column names, as written.</param>
/// <param name="Rows">The rows' raw values, typed where the file types them.</param>
internal sealed record TableFile(string Key, string Name, IReadOnlyList<string?> Header, IReadOnlyList<object?[]> Rows)
{
    /// <summary>A type per column the values alone would get wrong; empty to infer them all.</summary>
    public IReadOnlyList<ColumnType?> Hints { get; init; } = [];

    /// <summary>Whether the file has more than was read.</summary>
    public bool Truncated { get; init; }

    /// <summary>The rows the file or sheet holds, when the read counted them past its cap (R9.3); <see langword="null"/> when it didn't.</summary>
    public long? TotalRows { get; init; }

    /// <summary>Why the first row can't name the columns; <see langword="null"/> when it can, or wasn't checked.</summary>
    public string? Problem { get; init; }

    /// <summary>The first cells read as empty because they hold an error or a formula with no saved value, such as <c>C7</c>.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>How many cells that is in all.</summary>
    public int UnreadCount { get; init; }

    /// <summary>The typed table.</summary>
    /// <param name="name">Its name; <see langword="null"/> for <see cref="Name"/>.</param>
    /// <returns>The table.</returns>
    public Table ToTable(string? name = null) => TableBuilder.Build(name ?? Name, Header, Hints, Rows, Truncated, TotalRows);
}
