using System.Globalization;
using System.Text;
using NeuRail.Core.Expressions;

namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>table</c> → <c>text</c> converter (R2.9): a line with the table's name, row count and schema, then the
/// rows as a Markdown table, at most <see cref="TableLimits.TextRows"/> of them. The Step Inspector's preview starts with
/// the same text, so it shows the schema and the first rows. Use it through <see cref="BuiltInDataTypes.TableToText"/>.
/// </summary>
internal sealed class TableToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Table.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Write((Table)value);
    }

    /// <summary>Writes a table as text.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The schema line and the Markdown table.</returns>
    public static string Write(Table table)
    {
        var text = new StringBuilder();
        // A cut is said with both numbers when the read counted the source's rows (R9.3), so a model can say so too.
        text.Append(Cell(table.Name)).Append(" · ");
        if (table is { TotalRows: not null, Cut: { } cut })
        {
            text.Append(cut);
        }
        else
        {
            text.Append(table.Rows.Count).Append(table.Rows.Count == 1 ? " row" : " rows").Append(table.Truncated ? " (more in the source)" : string.Empty);
        }

        text.Append(" · ").AppendJoin(", ", table.Columns.Select(column => $"{Cell(column.Name)} ({TypeName(column.Type)})")).Append("\n\n");
        if (table.Columns.Count == 0)
        {
            return text.ToString().TrimEnd();
        }

        text.Append("| ").AppendJoin(" | ", table.Columns.Select(column => Cell(column.Name))).Append(" |\n");
        text.Append('|').AppendJoin('|', table.Columns.Select(column => column.Type == ColumnType.Number ? "---:" : "---")).Append("|\n");
        foreach (var row in table.Rows.Take(TableLimits.TextRows))
        {
            // Redaction at the source (spec §5.5b): a Confidential column's values never leave as text, so previews,
            // traces and prompts built from this text can't show them.
            text.Append("| ").AppendJoin(" | ", row.Select((cell, index) => Masked(table, index, cell))).Append(" |\n");
        }

        if (table.Rows.Count > TableLimits.TextRows)
        {
            text.Append("…and ").Append(table.Rows.Count - TableLimits.TextRows).Append(" more rows.\n");
        }

        return text.ToString().TrimEnd();
    }

    private static string Masked(Table table, int index, object? cell) =>
        index < table.Columns.Count && table.Columns[index].Sensitivity == Sensitivity.Confidential && cell is not (null or "")
            ? SensitivityHints.Mask
            : Cell(ToText(cell));

    /// <summary>A cell's value as text: a date at midnight UTC as <c>yyyy-MM-dd</c>, yes/no as <c>yes</c> or <c>no</c>, others as expressions write them.</summary>
    /// <param name="value">The cell.</param>
    /// <returns>The text; empty for an empty cell.</returns>
    public static string ToText(object? value) => value switch
    {
        DateTimeOffset date when date.TimeOfDay == TimeSpan.Zero && date.Offset == TimeSpan.Zero => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool flag => flag ? "yes" : "no",
        _ => ExpressionValues.ToText(value),
    };

    private static string TypeName(ColumnType type) => type switch
    {
        ColumnType.Number => "number",
        ColumnType.Date => "date",
        ColumnType.YesNo => "yes/no",
        _ => "text",
    };

    // Keeps each cell on its line and inside its column.
    /// <summary>Text for a Markdown table cell: <c>\</c> and <c>|</c> escaped, line ends as spaces. The chart converter uses it too.</summary>
    internal static string Cell(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal)
        .Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
}
