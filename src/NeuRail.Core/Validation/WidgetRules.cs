using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;

namespace NeuRail.Core.Validation;

/// <summary>
/// The rules between the properties of one widget (R7.15, DEC-148), read from its descriptor: a property that is required
/// when or unless another is set (FCH3004), and two ways of which only one may be used (FCH3003). They run in the browser
/// while you type and on the server, like <see cref="PropertyRules"/>.
/// </summary>
public static class WidgetRules
{
    /// <summary>Checks a widget's values against each other.</summary>
    /// <param name="properties">The widget's properties.</param>
    /// <param name="choices">The ways of which only one may be used.</param>
    /// <param name="valueOf">A property's value by its id, or its default when none is set.</param>
    /// <returns>The issues, with a property's id as their path; empty when the values fit.</returns>
    public static IEnumerable<ValidationIssue> Check(
        IEnumerable<PropertyDescriptor> properties, IEnumerable<PropertyChoice> choices, Func<string, JsonNode?> valueOf)
    {
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(valueOf);
        var known = properties as IReadOnlyList<PropertyDescriptor> ?? [.. properties];
        var conflicts =
            from choice in choices
            where IsSet(choice.Property)
            from other in choice.Others.Where(IsSet).Take(1)
            select (choice, other);
        foreach (var (choice, other) in conflicts)
        {
            // Each side says it, so whichever field the user looks at offers the way out.
            yield return Both(choice, choice.Property);
            yield return Both(choice, other);
        }

        foreach (var issue in known.Where(property => !IsSet(property.Id)).Select(Missing).OfType<ValidationIssue>())
        {
            yield return issue;
        }

        bool IsSet(string id) => !PropertyRules.IsEmpty(valueOf(id));

        PropertyRequirement? Unmet(PropertyDescriptor property) =>
            property.RequiredWhen is { } when && string.Equals(Text(valueOf(when.Properties[0])), when.Value, StringComparison.OrdinalIgnoreCase) ? when
            : property.RequiredUnless is { } unless && !unless.Properties.Any(IsSet) ? unless
            : null;

        ValidationIssue? Missing(PropertyDescriptor property) => Unmet(property) is { } requirement
            ? ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, requirement.Message, requirement.Recommendation).AtPath(property.Id)
            : null;

        ValidationIssue Both(PropertyChoice choice, string id) =>
            ValidationIssue.Error(IssueCodes.InvalidPropertyValue, choice.Message, choice.Recommendation).AtPath(id) with
            {
                Fix = new IssueFix($"Clear the {PropertyRules.Noun(known.FirstOrDefault(property => property.Id == id)?.Label ?? id)}", string.Empty, id),
            };
    }

    // An enum's or a switch's value as a file writes it; the binder reads an enum in any case, so its case doesn't count.
    private static string? Text(JsonNode? value) => value?.GetValueKind() switch
    {
        JsonValueKind.String => value.GetValue<string>(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };
}
