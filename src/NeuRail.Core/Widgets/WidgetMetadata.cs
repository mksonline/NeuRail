using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Core.Widgets;

/// <summary>
/// What reflection finds on a widget class: its attribute, ports and properties, checked once per type and cached.
/// Building it never creates a widget, so <see cref="WidgetBase"/>'s constructor can use it.
/// </summary>
internal sealed class WidgetMetadata
{
    private static readonly ConcurrentDictionary<Type, WidgetMetadata> Cache = new();

    private readonly ConstructorInfo _constructor;

    private WidgetMetadata(
        Type widgetType,
        WidgetAttribute widget,
        ConstructorInfo constructor,
        IReadOnlyList<PortMetadata> inputs,
        IReadOnlyList<PortMetadata> outputs,
        IReadOnlyList<PropertyMetadata> properties,
        IReadOnlyList<PropertyChoice> choices)
    {
        WidgetType = widgetType;
        Widget = widget;
        _constructor = constructor;
        Inputs = inputs;
        Outputs = outputs;
        Properties = properties;
        Choices = choices;
        Descriptors = [.. properties.Select(property => property.Descriptor)];
    }

    /// <summary>The widget class.</summary>
    public Type WidgetType { get; }

    /// <summary>The class's <see cref="WidgetAttribute"/>.</summary>
    public WidgetAttribute Widget { get; }

    /// <summary>The input ports, in declaration order.</summary>
    public IReadOnlyList<PortMetadata> Inputs { get; }

    /// <summary>The output ports, in declaration order.</summary>
    public IReadOnlyList<PortMetadata> Outputs { get; }

    /// <summary>The configurable properties, in declaration order.</summary>
    public IReadOnlyList<PropertyMetadata> Properties { get; }

    /// <summary>The ways of which only one may be used (<see cref="OneOfAttribute"/>), base classes included.</summary>
    public IReadOnlyList<PropertyChoice> Choices { get; }

    /// <summary>What the shared rules see of the properties, without their defaults.</summary>
    public IReadOnlyList<PropertyDescriptor> Descriptors { get; }

    /// <summary>Gets the metadata of a widget class, building and checking it on first use.</summary>
    /// <param name="widgetType">A class deriving from <see cref="WidgetBase"/>.</param>
    /// <returns>The cached metadata.</returns>
    /// <exception cref="InvalidOperationException">The class breaks a widget rule; the message says which.</exception>
    public static WidgetMetadata For(Type widgetType) => Cache.GetOrAdd(widgetType, Build);

    /// <summary>Finds a property by its id.</summary>
    /// <param name="id">The property id, for example <c>temperature</c>.</param>
    /// <returns>The property, or <see langword="null"/> when the widget has none with that id.</returns>
    public PropertyMetadata? FindProperty(string id) =>
        Properties.FirstOrDefault(property => string.Equals(property.Id, id, StringComparison.Ordinal));

    /// <summary>Creates a new instance of the widget class with its parameterless constructor.</summary>
    /// <returns>The new widget, with its default property values.</returns>
    public WidgetBase CreateInstance() =>
        (WidgetBase)_constructor.Invoke(BindingFlags.DoNotWrapExceptions, binder: null, parameters: null, culture: null);

    /// <summary>Gives every port instance of <paramref name="widget"/> its id.</summary>
    /// <param name="widget">A newly constructed widget.</param>
    public void BindPorts(WidgetBase widget)
    {
        foreach (var port in Inputs.Concat(Outputs))
        {
            var instance = port.GetPort(widget)
                ?? throw Invalid(WidgetType, $"port {port.Property.Name} is null; initialize it, e.g. {{ get; }} = new();");
            instance.Id = port.Id;
        }
    }

    private static WidgetMetadata Build(Type widgetType)
    {
        if (!widgetType.IsSubclassOf(typeof(WidgetBase)))
        {
            throw Invalid(widgetType, $"doesn't derive from {nameof(WidgetBase)}");
        }

        var widget = widgetType.GetCustomAttribute<WidgetAttribute>(inherit: false)
            ?? throw Invalid(widgetType, "has no [Widget] attribute");
        if (!Identifiers.IsValidTypeId(widget.Id))
        {
            throw Invalid(widgetType, $"has the type id \"{widget.Id}\"; use dot-separated lowercase segments, e.g. \"flowchemy.llm-chat\"");
        }

        if (widget.Version < 1)
        {
            throw Invalid(widgetType, "has a version below 1");
        }

        var inputs = new List<PortMetadata>();
        var outputs = new List<PortMetadata>();
        var properties = new List<PropertyMetadata>();
        foreach (var property in PublicProperties(widgetType))
        {
            var input = property.GetCustomAttribute<InputAttribute>();
            var output = property.GetCustomAttribute<OutputAttribute>();
            var setting = property.GetCustomAttribute<PropertyAttribute>();
            var declarations = (input is null ? 0 : 1) + (output is null ? 0 : 1) + (setting is null ? 0 : 1);
            if (declarations > 1)
            {
                throw Invalid(widgetType, $"property {property.Name} has more than one of [Input], [Output] and [Property]");
            }

            if (input is not null)
            {
                inputs.Add(PortMetadata.Create(widgetType, property, typeof(Input<>), input.Label, input.Required, input.Multiple, input.Description));
            }
            else if (output is not null)
            {
                outputs.Add(PortMetadata.Create(widgetType, property, typeof(Output<>), output.Label, false, false, output.Description) with { Branch = output.Branch });
            }
            else if (setting is not null)
            {
                properties.Add(PropertyMetadata.Create(widgetType, property, setting));
            }
            else if (typeof(Port).IsAssignableFrom(property.PropertyType))
            {
                throw Invalid(widgetType, $"port {property.Name} has no [Input] or [Output] attribute");
            }
        }

        EnsureUnique(widgetType, inputs.Concat(outputs).Select(port => port.Id), "ports");
        EnsureUnique(widgetType, properties.Select(property => property.Id), "properties");
        foreach (var property in properties.Where(property => property.Attribute.TargetHostProperty is not null))
        {
            var target = property.Attribute.TargetHostProperty!;
            if (!properties.Any(other => other.Property.Name == target && other.Kind == PropertyKind.String && other != property))
            {
                throw Invalid(widgetType, $"property {property.Property.Name} names the TargetHostProperty {target}, which isn't another string property of the widget");
            }
        }

        if (widget.VariablesProperty is { } variables
            && !properties.Any(property => property.Property.Name == variables && property.Kind is PropertyKind.String or PropertyKind.Dictionary or PropertyKind.Variables))
        {
            throw Invalid(widgetType, $"names the VariablesProperty {variables}, which isn't a string, dictionary or variables property of the widget");
        }

        if (widget.VariableOutputs && widget.VariablesProperty is null)
        {
            throw Invalid(widgetType, "has VariableOutputs, which needs a VariablesProperty");
        }

        // Checked last, so a broken port or property is reported before a missing constructor.
        var constructor = widgetType.GetConstructor(Type.EmptyTypes)
            ?? throw Invalid(widgetType, "needs a public parameterless constructor");
        return new WidgetMetadata(widgetType, widget, constructor, inputs, outputs, PropertyConditions.Resolve(widgetType, properties), PropertyConditions.Choices(widgetType, properties));
    }

    /// <summary>Public instance properties, base classes first, each class in declaration order.</summary>
    private static IEnumerable<PropertyInfo> PublicProperties(Type widgetType)
    {
        // Every widget class derives from WidgetBase (checked in Build), so the walk always ends there.
        var hierarchy = new Stack<Type>();
        for (var type = widgetType; type != typeof(WidgetBase); type = type.BaseType!)
        {
            hierarchy.Push(type);
        }

        return hierarchy.SelectMany(type => type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .OrderBy(property => property.MetadataToken));
    }

    private static void EnsureUnique(Type widgetType, IEnumerable<string> ids, string pluralKind)
    {
        var duplicate = ids.GroupBy(id => id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw Invalid(widgetType, $"has two {pluralKind} with the id \"{duplicate.Key}\"");
        }
    }

    /// <summary>Creates the exception for a widget class that breaks a rule.</summary>
    /// <param name="widgetType">The widget class.</param>
    /// <param name="problem">What is wrong, completing the sentence "Widget X …".</param>
    /// <returns>The exception to throw.</returns>
    internal static InvalidOperationException Invalid(Type widgetType, string problem) =>
        new($"Widget {widgetType.FullName} {problem}.");

    /// <summary>Converts a .NET property name to its id in workflow files.</summary>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The camelCase id.</returns>
    internal static string ToId(string propertyName) => JsonNamingPolicy.CamelCase.ConvertName(propertyName);
}
