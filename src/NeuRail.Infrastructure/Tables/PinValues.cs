using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Security;
using NeuRail.Infrastructure.Parsers;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// Pinned sample data (R3.24, DEC-091) as stored and as a run takes it. Text is kept with secrets redacted; a table is
/// kept as its header and cells in text, with Confidential cells as <c>••••</c> and secrets redacted, and is read back
/// with its column types inferred again, as a CSV is.
/// </summary>
public static class PinValues
{
    /// <summary>What a masked cell holds, as previews show it.</summary>
    public const string Masked = "••••";

    /// <summary>Text as stored: secrets redacted.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text to keep.</returns>
    public static string MaskText(string text) => SecretText.Redact(text);

    /// <summary>A table pasted as CSV (or tab-separated), with the first line naming the columns.</summary>
    /// <param name="csv">The pasted text.</param>
    /// <param name="name">The table's name.</param>
    /// <returns>The table, or <see langword="null"/> when there is no header line.</returns>
    public static Table? FromCsv(string csv, string name)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var separator = csv.Contains('\t', StringComparison.Ordinal) ? '\t' : CsvDocumentParser.DetectSeparator(csv);
        var rows = CsvDocumentParser.Parse(csv, separator, PinLimits(csv), TableLimits.MaxRows + 2);
        if (rows.Count == 0 || rows[0].Count == 0)
        {
            return null;
        }

        var body = rows.Skip(1).Take(TableLimits.MaxRows).Select(row => row.Cast<object?>().ToArray()).ToList();
        return Hinted(TableBuilder.Build(name, rows[0], [], body, rows.Count - 1 > TableLimits.MaxRows));
    }

    /// <summary>A table as stored: Confidential cells masked, secrets redacted, as JSON of its name, header and cells in text.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The JSON to keep.</returns>
    public static string StoreTable(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var confidential = table.Columns.Select(column => column.Sensitivity == Sensitivity.Confidential).ToList();
        var stored = new StoredTable(
            table.Name,
            [.. table.Columns.Select(column => column.Name)],
            [.. table.Rows.Select(row => (IReadOnlyList<string?>)[.. row.Select((cell, index) =>
                cell is null ? null : confidential[index] ? Masked : SecretText.Redact(Table.CellText(cell)))])]);
        return JsonSerializer.Serialize(stored, JsonSerializerOptions.Web);
    }

    /// <summary>A stored table, its column types inferred from its cells.</summary>
    /// <param name="json">What <see cref="StoreTable"/> gave.</param>
    /// <returns>The table.</returns>
    public static Table ReadTable(string json)
    {
        var stored = JsonSerializer.Deserialize<StoredTable>(json, JsonSerializerOptions.Web)
            ?? throw new JsonException("A pinned table is empty.");
        return Hinted(TableBuilder.Build(stored.Name, stored.Columns, [], [.. stored.Rows.Select(row => row.Cast<object?>().ToArray())], truncated: false));
    }

    // A pinned table has no labels of its own, so it gets the hints every Data Table read gets (DEC-108): a pin kept
    // before columns were tagged by default isn't used unlabelled.
    private static Table Hinted(Table table) => Core.Ontology.OntologySensitivity.Apply(table, null, null);

    // The parser's limit on characters read: the pin's own limit.
    private static int PinLimits(string csv) => Math.Min(csv.Length + 1, Data.PinRecord.MaxValueLength);

    private sealed record StoredTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string?>> Rows);
}
