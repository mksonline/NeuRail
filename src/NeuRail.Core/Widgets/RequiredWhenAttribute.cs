namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares that a property needs a value while another property has a given one (R7.15, DEC-148), such as Repeat Until's
/// condition while it stops on an expression. The editor shows it while typing and the server checks it (FCH3004).
/// </summary>
/// <param name="property">The other property's C# name, an enum or a switch.</param>
/// <param name="value">Its value, such as <c>StopCondition.Expression</c> or <see langword="true"/>.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RequiredWhenAttribute(string property, object value) : Attribute
{
    /// <summary>The other property's C# name.</summary>
    public string Property { get; } = property;

    /// <summary>The value that makes this property required.</summary>
    public object Value { get; } = value;

    /// <summary>What the user reads when the value is missing; empty for a sentence made from the labels.</summary>
    public string? Message { get; set; }

    /// <summary>What to do about it.</summary>
    public string? Recommendation { get; set; }
}
