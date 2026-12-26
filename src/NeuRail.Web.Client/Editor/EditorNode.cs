using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// One widget on the editor's canvas: the mutable counterpart of <see cref="WidgetNode"/>. Only
/// <see cref="EditorModel"/> changes it, and every change raises <see cref="Revision"/>, so its card re-renders only
/// when it changed.
/// </summary>
public sealed class EditorNode
{
    private readonly Dictionary<string, InputSettings> _inputs;
    private readonly List<string> _breakpoints = [];

    internal EditorNode(string id, string type, int version, WidgetDescriptor? descriptor, Position position, JsonObject? properties, IReadOnlyDictionary<string, InputSettings>? inputs)
    {
        Id = id;
        Type = type;
        Version = version;
        Descriptor = descriptor;
        X = position.X;
        Y = position.Y;
        Properties = properties ?? [];
        _inputs = inputs is null ? new(StringComparer.Ordinal) : new(inputs, StringComparer.Ordinal);
    }

    /// <summary>Gets the widget id, unique in the workflow.</summary>
    public string Id { get; }

    /// <summary>Gets the widget type id.</summary>
    public string Type { get; }

    /// <summary>Gets the widget version the node was saved with.</summary>
    public int Version { get; }

    /// <summary>Gets the widget's descriptor, or <see langword="null"/> when the server doesn't offer the type.</summary>
    public WidgetDescriptor? Descriptor { get; }

    /// <summary>The card's outputs: its type's, and one per variable of Variables (R9.10); none for an unknown type.</summary>
    public IReadOnlyList<PortDescriptor> Outputs => Descriptor?.OutputsOf(Properties) ?? [];

    /// <summary>Gets the optional display name.</summary>
    public string? Label { get; internal set; }

    /// <summary>Gets the name the card shows: the label, else the widget's name, else its type.</summary>
    public string DisplayName => Label ?? Descriptor?.Name ?? Type;

    /// <summary>Gets whether the card is collapsed (R9.16).</summary>
    public bool Collapsed { get; internal set; }

    /// <summary>Gets the left edge on the canvas.</summary>
    public double X { get; internal set; }

    /// <summary>Gets the top edge on the canvas.</summary>
    public double Y { get; internal set; }

    /// <summary>Gets whether the widget shows its own result, and under which name (R9.4); <see langword="null"/> to decide by itself.</summary>
    public ResultSettings? Result { get; internal set; }

    /// <summary>Gets a number that grows with every change to this node.</summary>
    public int Revision { get; internal set; }

    /// <summary>Gets the values set on the node, by property id; a missing one takes its default.</summary>
    public JsonObject Properties { get; }

    /// <summary>Gets the settings of the inputs that take several links, by input port id.</summary>
    public IReadOnlyDictionary<string, InputSettings> Inputs => _inputs;

    /// <summary>Gets the breakpoints set on the widget (DEC-070): <c>before</c> and checkpoint names, in the order set.</summary>
    public IReadOnlyList<string> Breakpoints => _breakpoints;

    /// <summary>Gets whether the run pauses before this widget when it stops at breakpoints (DEC-081).</summary>
    public bool BreaksBefore => _breakpoints.Contains(NeuRail.Core.Widgets.WidgetBase.BreakpointBefore, StringComparer.Ordinal);

    /// <summary>Gets the value of a property: the one set, else the widget's default.</summary>
    /// <param name="property">The property.</param>
    /// <returns>The value, or <see langword="null"/> when there is none.</returns>
    public JsonNode? ValueOf(PropertyDescriptor property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return Properties.TryGetPropertyValue(property.Id, out var value) ? value : property.Default;
    }

    /// <summary>Gets whether a property has a value set on the node, rather than its default.</summary>
    /// <param name="propertyId">The property id.</param>
    /// <returns><see langword="true"/> when the node sets the property.</returns>
    public bool IsSet(string propertyId) => Properties.ContainsKey(propertyId);

    /// <summary>Gets the named inputs of an input port, in card order.</summary>
    /// <param name="port">The input port id.</param>
    /// <returns>The names; empty when the input has none.</returns>
    public IReadOnlyList<string> NamesOf(string port) => _inputs.TryGetValue(port, out var settings) ? settings.Names ?? [] : [];

    internal void SetInput(string port, InputSettings settings)
    {
        if (settings.Names is not { Count: > 0 } && settings.Combine is null && settings.IfSourceFails is null)
        {
            _inputs.Remove(port);
        }
        else
        {
            _inputs[port] = settings with { Names = settings.Names is { Count: > 0 } names ? names : null };
        }
    }

    internal void SetBreakpoints(IEnumerable<string>? breakpoints)
    {
        // Materialize first: the caller may pass a query over this same list.
        var names = (breakpoints ?? []).Distinct(StringComparer.Ordinal).ToList();
        _breakpoints.Clear();
        _breakpoints.AddRange(names);
    }

    internal InputSettings InputOf(string port) => _inputs.TryGetValue(port, out var settings) ? settings : new InputSettings();

    internal WidgetNode ToWidgetNode() => new()
    {
        Id = Id,
        Type = Type,
        Version = Version,
        Label = Label,
        Position = new Position(X, Y),
        Properties = Properties.Count == 0 ? null : (JsonObject)Properties.DeepClone(),
        Inputs = _inputs.Count == 0 ? null : new Dictionary<string, InputSettings>(_inputs, StringComparer.Ordinal),
        Result = Result,
        Breakpoints = _breakpoints.Count == 0 ? null : [.. _breakpoints],
        Collapsed = Collapsed,
    };
}
