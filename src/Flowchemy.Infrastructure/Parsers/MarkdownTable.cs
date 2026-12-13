namespace Flowchemy.Infrastructure.Parsers;

/// <summary>
/// Writes rows of cells as a Markdown table: the first row is the header. Tables from spreadsheets, CSV files and Word
/// tables all read the same way to a model, and Markdown keeps the columns apart without a fixed width.
/// </summary>
internal static class MarkdownTable
{
    /// <summary>Writes the rows, padding short rows and dropping columns that are empty in every row.</summary>
    public static void Write(DocumentText text, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var width = rows.Max(row => row.Count);
        var used = Enumerable.Range(0, width).Where(column => rows.Any(row => column < row.Count && !string.IsNullOrWhiteSpace(row[column]))).ToList();
        if (used.Count == 0)
        {
            return;
        }

        for (var index = 0; index < rows.Count && !text.IsFull; index++)
        {
            var row = rows[index];
            text.AppendLine("| " + string.Join(" | ", used.Select(column => Cell(column < row.Count ? row[column] : string.Empty))) + " |");
            if (index == 0)
            {
                text.AppendLine("|" + string.Concat(Enumerable.Repeat(" --- |", used.Count)));
            }
        }
    }

    private static string Cell(string value) =>
        value.ReplaceLineEndings(" ").Replace("|", "\\|", StringComparison.Ordinal).Trim();
}
