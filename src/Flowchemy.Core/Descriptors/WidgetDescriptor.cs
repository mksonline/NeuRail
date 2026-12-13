using System.Reflection;
using Flowchemy.Core.Data;
using Flowchemy.Core.Widgets;

namespace Flowchemy.Core.Descriptors;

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

    /// <summary>The input ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Inputs { get; init; }

    /// <summary>The output ports, in declaration order.</summary>
    public required IReadOnlyList<PortDescriptor> Outputs { get; init; }

    /// <summary>The configurable properties, in declaration order.</summary>
    public required IReadOnlyList<PropertyDescriptor> Properties { get; init; }

    /// <summary>The external components the widget needs on the server, from its <see cref="RequiresAttribute"/>s (R1.54); empty when it needs none.</summary>
    public IReadOnlyList<RequirementDescriptor> Requirements { get; init; } = [];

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
            Inputs = [.. metadata.Inputs.Select(port => Describe(widgetType, port, dataTypes))],
            Outputs = [.. metadata.Outputs.Select(port => Describe(widgetType, port, dataTypes))],
            Properties = [.. metadata.Properties.Select(property => Describe(property, prototype))],
            Requirements = DescribeRequirements(widgetType),
        };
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
        return new PortDescriptor(port.Id, port.Label, dataType.Id, port.Required, port.Multiple, port.Description);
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
