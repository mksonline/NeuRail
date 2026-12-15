namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares an <see cref="Output{T}"/> property as an output port. The port id is the property name in camelCase, so
/// renaming the property is a breaking change.
/// </summary>
/// <param name="label">The label shown next to the port.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OutputAttribute(string label) : Attribute
{
    /// <summary>The label shown next to the port.</summary>
    public string Label { get; } = label;

    /// <summary>An optional tooltip for the port.</summary>
    public string? Description { get; set; }
}
