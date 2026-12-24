using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Descriptors;

/// <summary>
/// A widget type as the UI sees it, generated from the widget class: the browser renders the widget panel, node cards
/// and property editors from descriptors and never loads widget assemblies (<c>docs/ARCHITECTURE.md</c> §4).
/// </summary>
public sealed record WidgetDescriptor
{
    /// <summary>The stable type id, for example <c>flowchemy.text-input</c>.</summary>
    public required string TypeId { get; init; }

    /// <summary>The display name.</summary>
    public required string Name { get; init; }

    /// <summary>The widget panel category.</summary>
    public required string Category { get; init; }

    /// <summary>A Material icon name, if any.</summary>
    public string? Icon { get; init; }

    /// <summary>A one-sentence description, if any.</summary>
    public string? Description { get; init; }

    /// <summary>The widget version.</summary>
    public required int Version { get; init; }

    /// <summary>The words the widget is also found by (<see cref="WidgetAttribute.Keywords"/>, R4.18); empty for none.</summary>
    public IReadOnlyList<string> Keywords
    {
        get;

        // A descriptor written before keywords existed reads as having none, never as null.
        init => field = value ?? [];
    } = [];

    /// <summary>Who the widget panel offers the widget to (<see cref="WidgetAttribute.Audience"/>, R4.20).</summary>
    public WidgetAudience Audience { get; init; }

    /// <summary>
    /// The place of the widget's category in the panel (<see cref="WidgetCategories.OrderOf"/>, R4.20): lower comes
    /// first; categories that share a place are listed by name.
    /// </summary>
    public int CategoryOrder { get; init; }

    /// <summary>The input ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Inputs { get; init; }

    /// <summary>The output ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Outputs { get; init; }

    /// <summary>The configurable properties, in declaration order.</summary>
    public required IReadOnlyList<PropertyDescriptor> Properties { get; init; }

    /// <summary>The external components the widget needs on the server, from its <see cref="RequiresAttribute"/>s (R1.54); empty when it needs none.</summary>
    public IReadOnlyList<RequirementDescriptor> Requirements { get; init; } = [];

    /// <summary>
    /// The id of the property that names the run variables the widget sets (<see cref="WidgetAttribute.VariablesProperty"/>,
    /// DEC-074), or <see langword="null"/> when it sets none. <see cref="VariableNames"/> reads them from a node.
    /// </summary>
    public string? VariablesProperty { get; init; }

    /// <summary>
    /// Whether the widget is a starter (DEC-074): it has no inputs and sets run variables, such as Start. Starters run
    /// first and declare the run's inputs.
    /// </summary>
    [JsonIgnore]
    public bool IsStarter => Inputs.Count == 0 && VariablesProperty is not null;

    /// <summary>
    /// The frame a node of this widget holds, when it is a <see cref="IFrameWidget"/> (DEC-074); otherwise
    /// <see langword="null"/>.
    /// </summary>
    public FrameDescriptor? Frame { get; init; }

    /// <summary>Whether the owner of a frame can call the widget (<see cref="IFrameHelperWidget"/>, DEC-145): its required input takes the task, its first output gives the answer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsHelper { get; init; }

    /// <summary>
    /// What the widget does less in a draft run (<see cref="WidgetAttribute.DraftProfile"/>, DEC-089), or
    /// <see langword="null"/> when it runs the same in every mode.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DraftProfile { get; init; }

    /// <summary>The names of the run variables a node of this widget sets, from its <see cref="VariablesProperty"/>.</summary>
    /// <param name="properties">The node's property values.</param>
    /// <returns>The names, trimmed, empty ones left out; none when the widget sets no variables.</returns>
    public IEnumerable<string> VariableNames(JsonObject? properties)
    {
        if (VariablesProperty is null || properties?[VariablesProperty] is not { } value)
        {
            return [];
        }

        IEnumerable<string> names = value switch
        {
            JsonValue text when text.GetValueKind() == JsonValueKind.String => [text.GetValue<string>()],
            JsonObject pairs => pairs.Select(pair => pair.Key),
            _ => [],
        };
        return names.Select(name => name.Trim()).Where(name => name.Length > 0);
    }

    /// <summary>
    /// Every workspace tool a node of this widget names, whichever property names it (§7 of Iteration 7). The checks before
    /// a run, the lists of who uses a tool and the editor's confirmation all ask here, so none of them can miss one.
    /// </summary>
    /// <param name="properties">The node's property values; a property that isn't set counts with its default.</param>
    /// <returns>The tools, in the order the widget names them; names that are empty are left out.</returns>
    public IEnumerable<NamedTool> NamedTools(JsonObject? properties) => Properties
        .Where(property => property.Editor is Editors.Tool or Editors.Tools)
        .SelectMany(property => (properties?[property.Id] ?? property.Default) switch
        {
            JsonArray names => names.Select((name, i) => (property.Id, Path: $"{property.Id}[{i}]", Value: name)),
            var name => [(property.Id, Path: property.Id, Value: name)],
        })
        .Where(named => named.Value?.GetValueKind() == JsonValueKind.String)
        .Select(named => new NamedTool(named.Value!.GetValue<string>(), named.Id, named.Path))
        .Where(named => !string.IsNullOrWhiteSpace(named.Name));

    /// <summary>Describes a widget class.</summary>
    /// <typeparam name="TWidget">The widget class.</typeparam>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The class breaks a widget rule, or a port's type has no data type.</exception>
    public static WidgetDescriptor Create<TWidget>(DataTypeRegistry? dataTypes = null)
        where TWidget : WidgetBase, new() => Create(typeof(TWidget), dataTypes);

    /// <summary>Describes a widget class.</summary>
    /// <param name="widgetType">A concrete class deriving from <see cref="WidgetBase"/> with a public parameterless constructor.</param>
    /// <param name="dataTypes">The data types to map ports to; <see cref="DataTypeRegistry.Default"/> when <see langword="null"/>.</param>
    /// <returns>The descriptor.</returns>
    /// <exception cref="InvalidOperationException">The class breaks a widget rule, or a port's type has no data type.</exception>
    public static WidgetDescriptor Create(Type widgetType, DataTypeRegistry? dataTypes = null)
    {
        ArgumentNullException.ThrowIfNull(widgetType);
        dataTypes ??= DataTypeRegistry.Default;
        var metadata = WidgetMetadata.For(widgetType);
        var prototype = metadata.CreateInstance();

        return new WidgetDescriptor
        {
            TypeId = metadata.Widget.Id,
            Name = metadata.Widget.Name,
            Category = metadata.Widget.Category,
            Icon = metadata.Widget.Icon,
            Description = metadata.Widget.Description,
            Version = metadata.Widget.Version,
            Keywords = SplitKeywords(metadata.Widget.Keywords),
            Audience = metadata.Widget.Audience,
            CategoryOrder = WidgetCategories.OrderOf(metadata.Widget.Category),
            Inputs = [.. metadata.Inputs.Select(port => Describe(widgetType, port, dataTypes))],
            Outputs = [.. metadata.Outputs.Select(port => Describe(widgetType, port, dataTypes))],
            Properties = [.. metadata.Properties.Select(property => Describe(property, prototype))],
            Requirements = DescribeRequirements(widgetType),
            VariablesProperty = metadata.Widget.VariablesProperty is { } variables ? WidgetMetadata.ToId(variables) : null,
            Frame = DescribeFrame(metadata, prototype),
            IsHelper = prototype is IFrameHelperWidget,
            DraftProfile = metadata.Widget.DraftProfile,
        };
    }

    private static string[] SplitKeywords(string? keywords) =>
        keywords is null ? [] : [.. keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static FrameDescriptor? DescribeFrame(WidgetMetadata metadata, WidgetBase prototype)
    {
        if (prototype is not IFrameWidget frame)
        {
            return null;
        }

        metadata.BindPorts(prototype);
        return new FrameDescriptor(frame.ItemOutput.Id, frame.ResultInput.Id) { CallsHelpers = prototype is ICallingFrameWidget };
    }

    private static RequirementDescriptor[] DescribeRequirements(Type widgetType) =>
    [
        .. widgetType.GetCustomAttributes<RequiresAttribute>(inherit: false).Select(requires =>
            IsComponentId(requires.Component)
                ? new RequirementDescriptor(requires.Component, requires.MinVersion, requires.Purpose, requires.Alternative, requires.Optional)
                : throw WidgetMetadata.Invalid(widgetType, $"[Requires(\"{requires.Component}\")] needs a component id of lower-case letters, digits and hyphens")),
    ];

    private static bool IsComponentId(string? id) =>
        id is { Length: > 0 and <= 40 } && char.IsAsciiLetterLower(id[0]) && id.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');

    private static PortDescriptor Describe(Type widgetType, PortMetadata port, DataTypeRegistry dataTypes)
    {
        var dataType = dataTypes.Find(port.ValueType)
            ?? throw WidgetMetadata.Invalid(widgetType, $"port {port.Property.Name} carries {port.ValueType.Name}, which has no registered data type");
        return new PortDescriptor(port.Id, port.Label, dataType.Id, port.Required, port.Multiple, port.Description) { Branch = port.Branch };
    }

    private static PropertyDescriptor Describe(PropertyMetadata property, WidgetBase prototype)
    {
        var attribute = property.Attribute;
        return new PropertyDescriptor
        {
            Id = property.Id,
            Label = attribute.Label,
            Editor = property.Editor,
            ValueType = property.Kind.ToString().ToLowerInvariant(),
            Required = attribute.Required,
            Group = attribute.Group,
            Default = PropertyValues.ToJson(property, property.Property.GetValue(prototype)),
            Min = double.IsNaN(attribute.Min) ? null : attribute.Min,
            Max = double.IsNaN(attribute.Max) ? null : attribute.Max,
            Placeholder = attribute.Placeholder,
            Description = attribute.Description,
            Options = property.Kind == PropertyKind.Enum ? PropertyValues.EnumNames(property.ValueType) : null,
            SendsToServer = attribute.SendsToServer,
            TargetHostProperty = attribute.TargetHostProperty is { } target ? WidgetMetadata.ToId(target) : null,
        };
    }
}
