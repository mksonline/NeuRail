using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Descriptors;

/// <summary>A configurable widget property as the UI sees it: enough to render its editor and check its value.</summary>
public sealed record PropertyDescriptor
{
    /// <summary>The property id: its key in the workflow file, for example <c>temperature</c>.</summary>
    public required string Id { get; init; }

    /// <summary>The label shown on the node card.</summary>
    public required string Label { get; init; }

    /// <summary>The editor key, for example <c>number</c> (see <see cref="Editors"/>).</summary>
    public required string Editor { get; init; }

    /// <summary>The JSON value kind: <c>string</c>, <c>integer</c>, <c>number</c>, <c>boolean</c>, <c>enum</c>, <c>credential</c>, <c>tool</c>, <c>tools</c>, <c>file</c> or <c>dictionary</c>.</summary>
    public required string ValueType { get; init; }

    /// <summary>Whether the property must have a value before the widget runs.</summary>
    public required bool Required { get; init; }

    /// <summary>Where the property appears on the node card.</summary>
    public required PropertyGroup Group { get; init; }

    /// <summary>The default value as JSON, or <see langword="null"/> when there is none.</summary>
    public JsonNode? Default { get; init; }

    /// <summary>The smallest allowed number, if limited.</summary>
    public double? Min { get; init; }

    /// <summary>The largest allowed number, if limited.</summary>
    public double? Max { get; init; }

    /// <summary>The most characters a text may have, if limited (R7.15).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxLength { get; init; }

    /// <summary>The file types a path may end in, such as <c>.docx</c>, if limited (R7.15).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Extensions { get; init; }

    /// <summary>When the property needs a value because another has a given one (<see cref="RequiredWhenAttribute"/>, R7.15).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PropertyRequirement? RequiredWhen { get; init; }

    /// <summary>The properties of which one must be set when this one isn't (<see cref="RequiredUnlessAttribute"/>, R7.15).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PropertyRequirement? RequiredUnless { get; init; }

    /// <summary>A hint shown in an empty field.</summary>
    public string? Placeholder { get; init; }

    /// <summary>An optional tooltip.</summary>
    public string? Description { get; init; }

    /// <summary>For enums: the allowed values, in order.</summary>
    public IReadOnlyList<string>? Options { get; init; }

    /// <summary>Whether the widget sends the value to a server, so it may hold <c>$api:</c> references (R1.39, R1.50).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SendsToServer { get; init; }

    /// <summary>
    /// For a <see cref="SendsToServer"/> property: the id of the property that holds the URL the value goes to, or
    /// <see langword="null"/> (<see cref="PropertyAttribute.TargetHostProperty"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetHostProperty { get; init; }
}
