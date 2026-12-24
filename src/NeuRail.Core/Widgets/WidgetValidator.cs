using NeuRail.Core.Validation;

namespace NeuRail.Core.Widgets;

/// <summary>
/// Checks a configured widget: the rules its properties declare (<see cref="PropertyRules"/>, which the editor runs too)
/// and the widget's own <see cref="WidgetBase.Validate"/>. Import, Check and a run use it.
/// </summary>
public static class WidgetValidator
{
    /// <summary>Checks <paramref name="widget"/>'s current property values.</summary>
    /// <param name="widget">The configured widget.</param>
    /// <returns>Every issue found; issue paths are property ids.</returns>
    public static IReadOnlyList<ValidationIssue> Validate(WidgetBase widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        return
        [
            .. WidgetMetadata.For(widget.GetType()).Properties.SelectMany(property =>
                PropertyRules.Check(property.Descriptor, PropertyValues.ToJson(property, property.Property.GetValue(widget)))),
            .. widget.Validate(),
        ];
    }
}
