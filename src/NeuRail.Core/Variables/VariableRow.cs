using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.References;
using NeuRail.Core.Services;

namespace NeuRail.Core.Variables;

/// <summary>
/// One row of the Variables widget (R9.9, DEC-161): a name, and where its value comes from. In the workflow file it is an
/// object such as <c>{ "name": "Year", "type": "number", "from": "run", "required": true, "value": "2026" }</c>; what is
/// the default is left out.
/// </summary>
/// <param name="Name">The variable's name, which widgets read as <c>$var:Name</c>.</param>
public sealed record VariableRow(string Name)
{
    /// <summary>The most rows of one widget, as for run inputs.</summary>
    public const int MaxRows = RunInput.MaxInputs;

    /// <summary>The type its value must have; not used for a row from the project or the workspace, which have their own.</summary>
    public VariableType Type { get; init; }

    /// <summary>Where its value comes from.</summary>
    public VariableSource From { get; init; }

    /// <summary>
    /// The value typed here, or what a run uses when nobody gives one. It may use <c>$var:Name</c>: a variable of the
    /// project or the workspace, or one of a row above.
    /// </summary>
    public string? Value { get; init; }

    /// <summary>Whether a run needs a value; only for one asked before a run, where <see cref="Value"/> counts.</summary>
    public bool Required { get; init; }

    /// <summary>What is wrong with the row, or <see langword="null"/>. References are checked apart: they need the project.</summary>
    /// <returns>A sentence for the user.</returns>
    public string? Problem()
    {
        if (!ReferenceNames.IsValid(Name))
        {
            return $"\"{Name}\" can't be a variable's name. {ReferenceNames.Rule}";
        }

        if (From is VariableSource.Project or VariableSource.Workspace)
        {
            return null;
        }

        if (string.IsNullOrEmpty(Value))
        {
            return From == VariableSource.Here ? $"{Name} has no value." : null;
        }

        if (ReferenceSyntax.Variable.Tokenize(Value).Any(token => token.Kind == ReferenceTokenKind.Invalid))
        {
            return $"The value of {Name} has $var: without a name right after it.";
        }

        // What $var: brings in is checked when it is known, in the run.
        return VariableTypes.Problem(Type, Value, mayRefer: true) is { } wrong ? $"The value of {Name} {wrong}" : null;
    }

    /// <summary>The row as it is written in the workflow file.</summary>
    /// <returns>The JSON object.</returns>
    public JsonObject ToJson()
    {
        var json = new JsonObject { ["name"] = Name };
        if (Type != VariableType.Text)
        {
            json["type"] = VariableTypes.JsonName(Type);
        }

        if (From != VariableSource.Here)
        {
            json["from"] = SourceName(From);
        }

        if (Required)
        {
            json["required"] = true;
        }

        if (Value is not null)
        {
            json["value"] = Value;
        }

        return json;
    }

    /// <summary>Reads a row from the workflow file. A number or yes/no may be written as such, without quotes.</summary>
    /// <param name="node">The JSON.</param>
    /// <param name="row">The row, when it can be read.</param>
    /// <returns>Whether it could.</returns>
    public static bool TryFromJson(JsonNode? node, out VariableRow? row)
    {
        row = null;
        if (node is not JsonObject json
            || json.Any(pair => pair.Key is not ("name" or "type" or "from" or "required" or "value"))
            || Text(json["name"]) is not { } name
            || (json["type"] is { } typeNode ? VariableTypes.FromJsonName(Text(typeNode)) : VariableType.Text) is not { } type
            || (json["from"] is { } fromNode ? SourceOf(Text(fromNode)) : VariableSource.Here) is not { } from
            || (json["required"] is { } required && required.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
            || (json["value"] is { } valueNode && Text(valueNode, anyValue: true) is null))
        {
            return false;
        }

        row = new VariableRow(name.Trim())
        {
            Type = type,
            From = from,
            Required = json["required"]?.GetValueKind() == JsonValueKind.True,
            Value = Text(json["value"], anyValue: true),
        };
        return true;
    }

    /// <summary>Reads the rows a property holds, leaving out what can't be read.</summary>
    /// <param name="node">The property's value.</param>
    /// <returns>The rows, in order.</returns>
    public static IReadOnlyList<VariableRow> ReadAll(JsonNode? node) =>
        node is JsonArray rows ? [.. rows.Select(each => TryFromJson(each, out var row) ? row : null).OfType<VariableRow>()] : [];

    /// <summary>The run input a row asks for, when it is asked before a run.</summary>
    /// <returns>The input, or <see langword="null"/> for a row that isn't asked, or has no valid name.</returns>
    public RunInput? AsRunInput() =>
        From == VariableSource.Run && ReferenceNames.IsValid(Name) ? new RunInput(Name, Type, Required, string.IsNullOrEmpty(Value) ? null : Value) : null;

    /// <summary>The JSON name of a source: <c>here</c>, <c>run</c>, <c>project</c> or <c>workspace</c>.</summary>
    /// <param name="source">The source.</param>
    /// <returns>Its name.</returns>
    public static string SourceName(VariableSource source) => source switch
    {
        VariableSource.Run => "run",
        VariableSource.Project => "project",
        VariableSource.Workspace => "workspace",
        _ => "here",
    };

    private static VariableSource? SourceOf(string? name) => name switch
    {
        "here" => VariableSource.Here,
        "run" => VariableSource.Run,
        "project" => VariableSource.Project,
        "workspace" => VariableSource.Workspace,
        _ => null,
    };

    private static string? Text(JsonNode? node, bool anyValue = false) => node is not JsonValue value ? null : value.GetValueKind() switch
    {
        JsonValueKind.String => value.GetValue<string>(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False when anyValue => value.ToJsonString(),
        _ => null,
    };
}

/// <summary>Where a variable's value comes from. The closest wins: the run, the workflow, the project, the workspace (DEC-161).</summary>
public enum VariableSource
{
    /// <summary>Typed in the widget, for this workflow only.</summary>
    Here,

    /// <summary>Asked before each run.</summary>
    Run,

    /// <summary>The project's variable of that name (<see cref="Model.ProjectConfiguration.Variables"/>).</summary>
    Project,

    /// <summary>The variable of that name on the workspace's Variables page.</summary>
    Workspace,
}
