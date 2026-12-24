using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Validation;

/// <summary>
/// The rules a property declares, checked on its JSON value (R7.13, DEC-146): a required value (FCH3004) and a number's
/// range (FCH3003). The browser runs them while you type and the server before a save, a Check and a run, so both say the
/// same.
/// </summary>
public static class PropertyRules
{
    /// <summary>Checks one value.</summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value, or its default when none is set.</param>
    /// <returns>The issues, with the property's id as their path; empty when the value is fine.</returns>
    public static IEnumerable<ValidationIssue> Check(PropertyDescriptor property, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (property.Required && IsEmpty(value))
        {
            yield return ValidationIssue.Error(
                IssueCodes.RequiredPropertyMissing,
                $"\"{property.Label}\" is required.",
                $"Set it in the widget, or under \"{property.Id}\" in the file.").AtPath(property.Id);
        }
        else if (PropertyValues.TryGetNumber(value, out var number) && (number < property.Min || number > property.Max))
        {
            yield return ValidationIssue.Error(
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\" must be {Range(property)}.",
                "Choose a value in that range.").AtPath(property.Id);
        }
    }

    /// <summary>Whether a value counts as not set: none, blank text, or a list, table or file with nothing in it.</summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when there is nothing in it.</returns>
    public static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonValue text when text.GetValueKind() == JsonValueKind.String => string.IsNullOrWhiteSpace(text.GetValue<string>()),
        JsonObject pairs => pairs.Count == 0,
        JsonArray list => list.All(item => item is null or JsonValue && IsEmpty(item)),
        _ => false,
    };

    private static string Range(PropertyDescriptor property) => (property.Min, property.Max) switch
    {
        ({ } min, { } max) => string.Create(CultureInfo.InvariantCulture, $"a number from {min} to {max}"),
        ({ } min, null) => string.Create(CultureInfo.InvariantCulture, $"at least {min}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"at most {property.Max}"),
    };
}
