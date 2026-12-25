using NeuRail.Core.Validation;

namespace NeuRail.Core.Widgets;

/// <summary>
/// Checks a configured widget: the rules its properties declare (<see cref="PropertyRules"/> and <see cref="WidgetRules"/>, which the editor runs too)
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
        var metadata = WidgetMetadata.For(widget.GetType());
        var values = metadata.Properties.ToDictionary(property => property.Id, property => PropertyValues.ToJson(property, property.Property.GetValue(widget)), StringComparer.Ordinal);
        return
        [
            .. metadata.Descriptors.SelectMany(property => PropertyRules.Check(property, values[property.Id])),
            .. WidgetRules.Check(metadata.Descriptors, metadata.Choices, id => values[id]),
            .. widget.Validate(),
        ];
    }
}
