using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Reads a table out of text (R10.14, DEC-174): a JSON list with one object per row, as an agent is asked to write it,
/// or a Markdown table. One reader for the Table widget's text and for every output that asks a Hub's agent for rows,
/// so a text and an answer are read alike, and nothing but data comes out of either.
/// </summary>
internal static class TableText
{
    /// <summary>How an agent must write rows so they can be read: said after the request.</summary>
    /// <param name="columns">The columns wanted, in order; empty for the agent's own choice.</param>
    /// <returns>The sentence for the model.</returns>
    public static string Form(IReadOnlyList<string> columns) =>
        "Answer with only a JSON array that has one object per row, and no other text. Every object has the same keys"
        + (columns.Count == 0 ? string.Empty : ", exactly these: " + string.Join(", ", columns.Select(column => $"\"{column}\"")))
        + ". Write numbers as JSON numbers, without units or thousands separators, and null for a value you don't know.";

    /// <summary>The names of a comma-separated list of columns, trimmed, without repeats.</summary>
    /// <param name="list">The list, such as <c>department, total</c>.</param>
    /// <returns>The names in order.</returns>
    public static IReadOnlyList<string> Columns(string? list) =>
        [.. (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Reads the table a text holds.</summary>
    /// <param name="text">The text: a JSON list of objects, alone or inside other text, or a Markdown table.</param>
    /// <param name="columns">The columns wanted, in order; empty for the ones the text has.</param>
    /// <param name="name">The table's name.</param>
    /// <returns>The table, cut to a table's limits; <see langword="null"/> when the text holds none.</returns>
    public static Table? Parse(string? text, IReadOnlyList<string> columns, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var rows = JsonRows(text) ?? MarkdownRows(text);
        if (rows is null)
        {
            return null;
        }

        var names = (columns.Count > 0 ? columns : [.. rows.SelectMany(row => row.Keys).Distinct(StringComparer.OrdinalIgnoreCase)])
            .Where(column => !string.IsNullOrWhiteSpace(column) && column.Length <= TableLimits.MaxNameLength)
            .Take(TableLimits.MaxColumns)
            .ToList();
        if (names.Count == 0)
        {
            return null;
        }

        var kept = rows.Take(TableLimits.MaxRows).ToList();
        var types = names.Select(column => TypeOf(kept.Select(row => row.GetValueOrDefault(column)))).ToList();
        var cells = kept.Select(row => (IReadOnlyList<object?>)[.. names.Select((column, index) => Cell(row.GetValueOrDefault(column), types[index]))]).ToList();
        return new Table(name, [.. names.Select((column, index) => new TableColumn(column, types[index]))], cells);
    }

    // A column is numbers or yes/no only when every value it has is one; anything else is text.
    private static ColumnType TypeOf(IEnumerable<object?> values)
    {
        var present = values.Where(value => value is not null).ToList();
        return present.Count == 0 ? ColumnType.Text
            : present.All(value => value is decimal) ? ColumnType.Number
            : present.All(value => value is bool) ? ColumnType.YesNo
            : ColumnType.Text;
    }

    private static object? Cell(object? value, ColumnType type) => value switch
    {
        null => null,
        _ when type != ColumnType.Text => value,
        string text => text.Length > TableLimits.MaxCellLength ? text[..TableLimits.MaxCellLength] : text,
        _ => Table.CellText(value),
    };

    // The rows of a JSON list of objects: the whole text, a fenced block, or what stands between the first [ and the last ].
    private static List<Dictionary<string, object?>>? JsonRows(string text)
    {
        var start = text.IndexOf('[', StringComparison.Ordinal);
        var end = text.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return null;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text[start..(end + 1)], documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, MaxDepth = 8 });
        }
        catch (JsonException)
        {
            return null;
        }

        if (node is not JsonArray list || list.Count == 0 || !list.All(item => item is JsonObject))
        {
            return null;
        }

        return [.. list.Select(item => Row(item!.AsObject().Select(pair => (pair.Key.Trim(), Value(pair.Value)))))];
    }

    // A name written twice in one row ("Name" and "name") keeps its first value: a model's slip, not a failure.
    private static Dictionary<string, object?> Row(IEnumerable<(string Name, object? Value)> cells)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in cells)
        {
            row.TryAdd(name, value);
        }

        return row;
    }

    private static object? Value(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<decimal>(out var number) => number,
        JsonValue value when value.GetValueKind() is JsonValueKind.True or JsonValueKind.False => value.GetValue<bool>(),
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    // The rows of a Markdown table: a line of names, a line of dashes, then one line per row.
    private static List<Dictionary<string, object?>>? MarkdownRows(string text)
    {
        var lines = text.Split('\n').Select(line => line.Trim()).ToList();
        var rule = lines.FindIndex(1, line => line.Contains('-', StringComparison.Ordinal) && line.Contains('|', StringComparison.Ordinal) && line.All(character => character is '|' or '-' or ':' or ' '));
        if (rule < 1 || !lines[rule - 1].Contains('|', StringComparison.Ordinal))
        {
            return null;
        }

        var names = Split(lines[rule - 1]);
        if (names.Count == 0 || names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
        {
            return null;
        }

        var rows = new List<Dictionary<string, object?>>();
        foreach (var line in lines.Skip(rule + 1).TakeWhile(line => line.Contains('|', StringComparison.Ordinal)))
        {
            var cells = Split(line);
            rows.Add(Row(names.Select((column, index) => (column, index < cells.Count ? Read(cells[index]) : null))));
        }

        return rows;
    }

    private static List<string> Split(string line)
    {
        var inner = line.Trim();
        inner = inner.StartsWith('|') ? inner[1..] : inner;
        inner = inner.EndsWith('|') ? inner[..^1] : inner;
        return [.. inner.Split('|').Select(cell => cell.Trim())];
    }

    // A Markdown cell: a number when it reads as one in the invariant culture, with or without thousands separators.
    private static object? Read(string cell) =>
        cell.Length == 0 ? null
        : decimal.TryParse(cell, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number
        : cell;
}
