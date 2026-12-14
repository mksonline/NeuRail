namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares an <see cref="Input{T}"/> property as an input port. The port id is the property name in camelCase, so
/// renaming the property is a breaking change.
/// </summary>
/// <param name="label">The label shown next to the port.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InputAttribute(string label) : Attribute
{
    /// <summary>The label shown next to the port.</summary>
    public string Label { get; } = label;

    /// <summary>Whether the widget needs a value on this port to run; <see langword="true"/> by default.</summary>
    public bool Required { get; set; } = true;

    /// <summary>Whether the port accepts several links; read them with <see cref="IWidgetContext.GetAll{T}"/>.</summary>
    public bool Multiple { get; set; }

    /// <summary>An optional tooltip for the port.</summary>
    public string? Description { get; set; }
}
