using System.Globalization;
using System.Text.Json.Nodes;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// JSON forms of widget values kept as artifacts (DEC-092): table cells by column type, tables and chart specs. Shared by
/// Data Table, Extract and Chart.
/// </summary>
internal static class ArtifactJson
{
    /// <summary>A cell as JSON: text, number, date (round-trip text) or yes/no; <see langword="null"/> for an empty cell.</summary>
    public static JsonNode? Cell(object? value) => value switch
    {
        null => null,
        string text => JsonValue.Create(text),
        decimal number => JsonValue.Create(number),
        DateTimeOffset date => JsonValue.Create(date.ToString("O", CultureInfo.InvariantCulture)),
        bool flag => JsonValue.Create(flag),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
    };

    /// <summary>A cell read back as its column's type; a value that doesn't fit is empty.</summary>
    public static object? Cell(JsonNode? node, ColumnType type)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        return type switch
        {
            ColumnType.Number when value.TryGetValue<decimal>(out var number) => number,
            ColumnType.Date when value.TryGetValue<string>(out var text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date) => date,
            ColumnType.YesNo when value.TryGetValue<bool>(out var flag) => flag,
            ColumnType.Text when value.TryGetValue<string>(out var text) => text,
            _ => null,
        };
    }

    /// <summary>A table as JSON: its name, columns with types and labels, rows and whether it was cut.</summary>
    public static JsonObject Table(Table table)
    {
        var json = TableJson(table);
        if (table.TotalRows is { } total)
        {
            json["totalRows"] = total;
        }

        return json;
    }

    private static JsonObject TableJson(Table table) => new()
    {
        ["name"] = table.Name,
        ["columns"] = new JsonArray([.. table.Columns.Select(column => (JsonNode)new JsonObject
        {
            ["name"] = column.Name,
            ["type"] = column.Type.ToString(),
            ["sensitivity"] = column.Sensitivity?.ToString(),
        })]),
        ["rows"] = new JsonArray([.. table.Rows.Select(row => (JsonNode)new JsonArray([.. row.Select(Cell)]))]),
        ["truncated"] = table.Truncated,
    };

    /// <summary>The highest sensitivity of a table's columns, or <see langword="null"/> when none is labelled.</summary>
    public static Sensitivity? Highest(Table table) => table.Columns.Max(column => column.Sensitivity);

    /// <summary>A chart's spec as JSON, for its key.</summary>
    public static JsonObject Chart(ChartSpec spec) => new()
    {
        ["kind"] = spec.Kind.ToString(),
        ["title"] = spec.Title,
        ["xLabel"] = spec.XLabel,
        ["yLabel"] = spec.YLabel,
        ["labels"] = new JsonArray([.. spec.Labels.Select(label => (JsonNode?)JsonValue.Create(label))]),
        ["x"] = spec.X is null ? null : new JsonArray([.. spec.X.Select(x => (JsonNode?)(x is { } v ? JsonValue.Create(v) : null))]),
        ["series"] = new JsonArray([.. spec.Series.Select(series => (JsonNode)new JsonObject
        {
            ["name"] = series.Name,
            ["values"] = new JsonArray([.. series.Values.Select(v => (JsonNode?)(v is { } value ? JsonValue.Create(value) : null))]),
        })]),
    };
}
