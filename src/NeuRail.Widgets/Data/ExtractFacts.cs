using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Widgets.Shared;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Data;

/// <summary>
/// One frozen extraction per document (spec §4, DEC-092): the rows a model found in a document, kept as an
/// <c>inferences/&lt;document&gt;--facts</c> artifact under a key of the document, the fields, the row rule, the model and
/// its options and the prompt. Reused until one of them changes, so a rerun makes no model call.
/// </summary>
internal static class ExtractFacts
{
    /// <summary>The version of the extraction: raise it when the same reply would now give different rows.</summary>
    public const int Version = 1;

    /// <summary>The key of one document's extraction.</summary>
    /// <remarks>Regenerate hints (DEC-093) join the key only when there are any, so keys made before them still match.</remarks>
    public static ArtifactKey Key(ExtractWidget widget, IReadOnlyList<ExtractField> fields, ChatOptions options, string instructions, string name, IReadOnlyList<string> lines, IReadOnlyList<string>? hints = null) =>
        ArtifactKey.Create(
            "extract",
            Version,
            WithHints(new JsonObject
            {
                ["fields"] = new JsonArray([.. fields.Select(field => (JsonNode)new JsonObject
                {
                    ["name"] = field.Name,
                    ["type"] = field.TypeWord,
                    ["description"] = field.Description,
                })]),
                ["rowPer"] = widget.RowPer.ToString(),
                ["entity"] = widget.Entity,
                ["model"] = new JsonObject
                {
                    ["id"] = options.ModelId,
                    ["temperature"] = options.Temperature,
                    ["topP"] = options.TopP,
                    ["maxOutputTokens"] = options.MaxOutputTokens,
                    ["seed"] = options.Seed,
                },
                ["prompt"] = ArtifactHash.OfText(instructions),
            }, hints),
            [ArtifactHash.OfText(name), ArtifactHash.OfText(string.Join('\n', lines))]);

    private static JsonObject WithHints(JsonObject parameters, IReadOnlyList<string>? hints)
    {
        if (hints is { Count: > 0 })
        {
            parameters["hints"] = new JsonArray([.. hints.Select(hint => (JsonNode?)JsonValue.Create(hint))]);
        }

        return parameters;
    }

    /// <summary>The rows as JSON: each value by its field's type, with the line it cites.</summary>
    public static JsonObject Write(string name, IReadOnlyList<ExtractReply.Row> rows) => new()
    {
        ["document"] = name,
        ["rows"] = new JsonArray([.. rows.Select(row => (JsonNode)new JsonObject
        {
            ["values"] = new JsonArray([.. row.Values.Select(ArtifactJson.Cell)]),
            ["lines"] = new JsonArray([.. row.Lines.Select(line => (JsonNode?)(line is { } n ? JsonValue.Create(n) : null))]),
        })]),
    };

    /// <summary>The rows read back, or <see langword="null"/> when the JSON doesn't fit the fields or the document's lines.</summary>
    public static IReadOnlyList<ExtractReply.Row>? Read(JsonObject kept, IReadOnlyList<ExtractField> fields, int lineCount)
    {
        if (kept["rows"] is not JsonArray rows)
        {
            return null;
        }

        var found = new List<ExtractReply.Row>(rows.Count);
        foreach (var row in rows)
        {
            if (row?["values"] is not JsonArray values || row["lines"] is not JsonArray lines || values.Count != fields.Count || lines.Count != fields.Count)
            {
                return null;
            }

            var cited = new int?[fields.Count];
            for (var i = 0; i < fields.Count; i++)
            {
                cited[i] = lines[i] is JsonValue line && line.TryGetValue<int>(out var n) && n >= 1 && n <= lineCount ? n : null;
            }

            found.Add(new ExtractReply.Row([.. fields.Select((field, i) => ArtifactJson.Cell(values[i], field.Type))], cited));
        }

        return found;
    }
}
