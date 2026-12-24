using System.Globalization;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Widgets;

/// <summary>
/// Checks a configured widget: required properties (FCH3004), numeric ranges (FCH3003) and the widget's own
/// <see cref="WidgetBase.Validate"/>. The editor, import and run all use it.
/// </summary>
public static class WidgetValidator
{
    /// <summary>Checks <paramref name="widget"/>'s current property values.</summary>
    /// <param name="widget">The configured widget.</param>
    /// <returns>Every issue found; issue paths are property ids.</returns>
    public static IReadOnlyList<ValidationIssue> Validate(WidgetBase widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        var issues = new List<ValidationIssue>();
        foreach (var property in WidgetMetadata.For(widget.GetType()).Properties)
        {
            var attribute = property.Attribute;
            var value = property.Property.GetValue(widget);
            if (attribute.Required && IsEmpty(value))
            {
                var issue = ValidationIssue.Error(
                    IssueCodes.RequiredPropertyMissing,
                    $"\"{attribute.Label}\" is required.",
                    $"Set it in the widget, or under \"{property.Id}\" in the file.");
                issues.Add(issue.AtPath(property.Id));
            }
            else if (property.Kind is PropertyKind.Integer or PropertyKind.Number
                && value is not null
                && IsOutOfRange(attribute, Convert.ToDouble(value, CultureInfo.InvariantCulture)))
            {
                var issue = ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{attribute.Label}\" must be {RangeText(attribute)}.",
                    "Choose a value in that range.");
                issues.Add(issue.AtPath(property.Id));
            }
        }

        issues.AddRange(widget.Validate());
        return issues;
    }

    private static bool IsEmpty(object? value) => value switch
    {
        null => true,
        string text => string.IsNullOrWhiteSpace(text),
        CredentialRef credential => credential.IsEmpty,
        AssistantRef assistant => assistant.IsEmpty,
        ToolRef tool => tool.IsEmpty,
        IReadOnlyList<ToolRef> tools => tools.All(tool => tool.IsEmpty),
        FileRef file => file.IsEmpty,
        QueryText query => query.IsEmpty,
        IEnumerable<KeyValuePair<string, string>> pairs => !pairs.Any(),
        _ => false,
    };

    private static bool IsOutOfRange(PropertyAttribute attribute, double value) =>
        (!double.IsNaN(attribute.Min) && value < attribute.Min) || (!double.IsNaN(attribute.Max) && value > attribute.Max);

    private static string RangeText(PropertyAttribute attribute) => (double.IsNaN(attribute.Min), double.IsNaN(attribute.Max)) switch
    {
        (false, false) => string.Create(CultureInfo.InvariantCulture, $"a number from {attribute.Min} to {attribute.Max}"),
        (false, true) => string.Create(CultureInfo.InvariantCulture, $"at least {attribute.Min}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"at most {attribute.Max}"),
    };
}
