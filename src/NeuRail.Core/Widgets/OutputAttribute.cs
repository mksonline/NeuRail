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

    /// <summary>
    /// Whether this is a branch output, which the widget may leave empty on purpose, as If / Else leaves the exit it
    /// doesn't take (DEC-074). Links from an empty branch output are "not taken": the widgets that depend only on them
    /// are skipped as not taken instead of failing the run. An ordinary output left empty is still "no value".
    /// </summary>
    public bool Branch { get; set; }
}
