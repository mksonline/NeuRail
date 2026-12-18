using System.Text.Json.Nodes;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Widgets;

/// <summary>
/// Moves property values between a widget node's JSON (<c>properties</c> in the workflow file) and a widget instance.
/// Saving, export, import and runs all go through it, so they agree on every value.
/// </summary>
public static class WidgetPropertyBinder
{
    /// <summary>
    /// Sets a widget's properties from JSON. Properties missing from the JSON, or <see langword="null"/> in it, keep
    /// their defaults; values of the wrong type are reported and also keep their defaults.
    /// </summary>
    /// <param name="widget">The widget to configure.</param>
    /// <param name="properties">The node's <c>properties</c> object, if any.</param>
    /// <returns>FCH3002 warnings for unknown properties and FCH3003 errors for values of the wrong type.</returns>
    public static IReadOnlyList<ValidationIssue> Bind(WidgetBase widget, JsonObject? properties)
    {
        ArgumentNullException.ThrowIfNull(widget);
        var issues = new List<ValidationIssue>();
        if (properties is null)
        {
            return issues;
        }

        var metadata = WidgetMetadata.For(widget.GetType());
        foreach (var (id, node) in properties)
        {
            var property = metadata.FindProperty(id);
            if (property is null)
            {
                var suggestion = Suggestions.Closest(id, metadata.Properties.Select(candidate => candidate.Id));
                var issue = ValidationIssue.Warning(
                    IssueCodes.UnknownProperty,
                    $"{metadata.Widget.Name} has no property \"{id}\"; it is ignored.",
                    suggestion is null ? "Remove it, or check its spelling." : $"Did you mean \"{suggestion}\"? Otherwise remove it.");
                issues.Add(issue.AtPath(id));
            }
            else if (node is not null && PropertyValues.TryFromJson(property, node, out var value))
            {
                property.Property.SetValue(widget, value);
            }
            else if (node is not null)
            {
                var issue = ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    $"\"{property.Attribute.Label}\" must be {PropertyValues.Describe(property)}.",
                    "Change the value, or remove it to use the default.");
                issues.Add(issue.AtPath(id));
            }
        }

        return issues;
    }

    /// <summary>
    /// Gives a widget's <see cref="QueryText"/> property the values of its parameters (C4): the engine calls it after
    /// <see cref="Bind"/>, which sets the query's text with <c>@p1</c>, <c>@p2</c>, … in place of its fills. The values never
    /// go into the text.
    /// </summary>
    /// <param name="widget">The widget.</param>
    /// <param name="propertyId">The query property's id.</param>
    /// <param name="parameters">The values by parameter name, without <c>@</c>.</param>
    /// <exception cref="ArgumentException">The widget has no query property with that id.</exception>
    public static void SetQueryParameters(WidgetBase widget, string propertyId, IReadOnlyDictionary<string, object?> parameters)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(propertyId);
        ArgumentNullException.ThrowIfNull(parameters);
        var property = WidgetMetadata.For(widget.GetType()).FindProperty(propertyId);
        if (property?.Kind != PropertyKind.Query)
        {
            throw new ArgumentException($"{widget.GetType().Name} has no query property \"{propertyId}\".", nameof(propertyId));
        }

        var query = property.Property.GetValue(widget) as QueryText ?? new QueryText(string.Empty);
        property.Property.SetValue(widget, query with { Parameters = parameters });
    }

    /// <summary>Reads a widget's property values as JSON, in declaration order, leaving out empty values.</summary>
    /// <param name="widget">The widget to read.</param>
    /// <returns>The node's <c>properties</c> object.</returns>
    public static JsonObject Capture(WidgetBase widget)
    {
        ArgumentNullException.ThrowIfNull(widget);
        var properties = new JsonObject();
        foreach (var property in WidgetMetadata.For(widget.GetType()).Properties)
        {
            if (PropertyValues.ToJson(property, property.Property.GetValue(widget)) is { } node)
            {
                properties[property.Id] = node;
            }
        }

        return properties;
    }
}
