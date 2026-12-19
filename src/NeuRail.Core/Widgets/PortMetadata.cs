using System.Reflection;

namespace NeuRail.Core.Widgets;

/// <summary>One input or output port of a widget class.</summary>
/// <param name="Id">The port id: the property name in camelCase.</param>
/// <param name="Property">The <see cref="Input{T}"/> or <see cref="Output{T}"/> property.</param>
/// <param name="ValueType">The <c>T</c> of the port.</param>
/// <param name="Label">The label shown next to the port.</param>
/// <param name="Required">Whether an input needs a value to run; always <see langword="false"/> for outputs.</param>
/// <param name="Multiple">Whether an input accepts several links; always <see langword="false"/> for outputs.</param>
/// <param name="Description">An optional tooltip.</param>
internal sealed record PortMetadata(
    string Id, PropertyInfo Property, Type ValueType, string Label, bool Required, bool Multiple, string? Description)
{
    /// <summary>Whether an output is a branch output (<see cref="OutputAttribute.Branch"/>); always <see langword="false"/> for inputs.</summary>
    public bool Branch { get; init; }

    /// <summary>Gets the port instance of a widget.</summary>
    /// <param name="widget">The widget.</param>
    /// <returns>The port, or <see langword="null"/> when the property wasn't initialized.</returns>
    public Port? GetPort(WidgetBase widget) => (Port?)Property.GetValue(widget);

    /// <summary>Returns whether an input port has a value in <paramref name="context"/>.</summary>
    /// <param name="widget">The widget that owns the port.</param>
    /// <param name="context">The running widget's context.</param>
    /// <returns><see langword="true"/> when at least one value is linked.</returns>
    public bool HasValue(WidgetBase widget, IWidgetContext context) => ((IInputPort)GetPort(widget)!).HasValue(context);

    /// <summary>Checks a port property and describes it.</summary>
    /// <param name="widgetType">The widget class.</param>
    /// <param name="property">The port property.</param>
    /// <param name="portType"><c>typeof(Input&lt;&gt;)</c> or <c>typeof(Output&lt;&gt;)</c>.</param>
    /// <param name="label">The label from the attribute.</param>
    /// <param name="required">Whether an input is required.</param>
    /// <param name="multiple">Whether an input accepts several links.</param>
    /// <param name="description">The tooltip from the attribute.</param>
    /// <returns>The port's metadata.</returns>
    /// <exception cref="InvalidOperationException">The property's type doesn't match its attribute.</exception>
    public static PortMetadata Create(
        Type widgetType, PropertyInfo property, Type portType, string label, bool required, bool multiple, string? description)
    {
        var type = property.PropertyType;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != portType)
        {
            throw WidgetMetadata.Invalid(widgetType, $"port {property.Name} must be declared as {portType.Name[..^2]}<T>");
        }

        return new PortMetadata(WidgetMetadata.ToId(property.Name), property, type.GetGenericArguments()[0], label, required, multiple, description);
    }
}
