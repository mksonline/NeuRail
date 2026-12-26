using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace NeuRail.Core.Model;

/// <summary>
/// One widget instance in a workflow. Property values stay as JSON, so any widget can be stored, edited and
/// exported generically, including in the browser, which never loads widget assemblies.
/// </summary>
public sealed record WidgetNode
{
    /// <summary>The widget id, unique in the workflow (lowercase letters, digits and <c>-</c>, 1 to 64 characters).</summary>
    public required string Id { get; init; }

    /// <summary>The widget type id, for example <c>flowchemy.llm-chat</c>.</summary>
    public required string Type { get; init; }

    /// <summary>The version of the widget type this node was saved with.</summary>
    public required int Version { get; init; }

    /// <summary>An optional display name; the widget's name is shown when it is missing.</summary>
    public string? Label { get; init; }

    /// <summary>The position of the node on the canvas.</summary>
    public required Position Position { get; init; }

    /// <summary>The configured property values by property id; omitted properties take their defaults.</summary>
    public JsonObject? Properties { get; init; }

    /// <summary>
    /// Settings of the input ports that take several links, by input port id: named inputs, Combine and If a source
    /// fails (R1.48). <see langword="null"/> when no input has any.
    /// </summary>
    public IReadOnlyDictionary<string, InputSettings>? Inputs { get; init; }

    /// <summary>
    /// Whether the node shows its own result, and under which name (R9.4); <see langword="null"/> to decide by itself.
    /// </summary>
    public ResultSettings? Result { get; init; }

    /// <summary>
    /// Gets the breakpoints set on the widget (DEC-070): <c>before</c> and checkpoint names. An editor run that
    /// stops at breakpoints pauses at them (DEC-081). <see langword="null"/> when none is set.
    /// </summary>
    public IReadOnlyList<string>? Breakpoints { get; init; }

    /// <summary>
    /// Whether the card is collapsed on the canvas (R9.16): it shows its name, ports, links, run status and problems.
    /// Part of the view, like the pan and zoom, so it isn't in the hash that names a version (DEC-153).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Collapsed { get; init; }
}
