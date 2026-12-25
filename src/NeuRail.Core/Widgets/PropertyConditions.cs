using System.Reflection;
using NeuRail.Core.Descriptors;

namespace NeuRail.Core.Widgets;

/// <summary>
/// Reads the rules between a widget's properties (<see cref="RequiredWhenAttribute"/>, <see cref="RequiredUnlessAttribute"/>
/// and <see cref="OneOfAttribute"/>) into what its descriptor carries, and refuses one that names a property or a value the
/// widget doesn't have, so a typo shows when the widget is registered.
/// </summary>
internal static class PropertyConditions
{
    /// <summary>Adds each property's conditions to its descriptor.</summary>
    /// <param name="widgetType">The widget class.</param>
    /// <param name="properties">Its properties.</param>
    /// <returns>The properties.</returns>
    public static IReadOnlyList<PropertyMetadata> Resolve(Type widgetType, IReadOnlyList<PropertyMetadata> properties) => [.. properties.Select(property =>
    {
        var when = property.Property.GetCustomAttribute<RequiredWhenAttribute>();
        var unless = property.Property.GetCustomAttribute<RequiredUnlessAttribute>();
        return when is null && unless is null ? property : property with
        {
            Descriptor = property.Descriptor with
            {
                RequiredWhen = when is null ? null : When(widgetType, properties, property, when),
                RequiredUnless = unless is null ? null : Unless(widgetType, properties, property, unless),
            },
        };
    })];

    /// <summary>The ways of which only one may be used, the base classes' first.</summary>
    /// <param name="widgetType">The widget class.</param>
    /// <param name="properties">Its properties.</param>
    /// <returns>The choices.</returns>
    public static IReadOnlyList<PropertyChoice> Choices(Type widgetType, IReadOnlyList<PropertyMetadata> properties) =>
    [
        .. widgetType.GetCustomAttributes<OneOfAttribute>(inherit: true).Select(choice =>
        {
            var one = Named(widgetType, properties, choice.Property, "[OneOf]");
            var others = choice.Others.Select(name => Named(widgetType, properties, name, "[OneOf]")).ToList();
            if (others.Count == 0)
            {
                throw WidgetMetadata.Invalid(widgetType, "has a [OneOf] that names no other property");
            }

            return new PropertyChoice(
                one.Id,
                [.. others.Select(other => other.Id)],
                choice.Message ?? $"Set \"{one.Attribute.Label}\", or {Labels(others, " and ")}, not both.",
                choice.Recommendation ?? $"Clear \"{one.Attribute.Label}\", or clear {Labels(others, " and ")}.");
        }),
    ];

    private static PropertyRequirement When(Type widgetType, IReadOnlyList<PropertyMetadata> properties, PropertyMetadata property, RequiredWhenAttribute rule)
    {
        var other = Named(widgetType, properties, rule.Property, "[RequiredWhen]", property);
        var value = rule.Value switch
        {
            bool isOn when other.Kind == PropertyKind.Boolean => isOn ? "true" : "false",
            Enum member when member.GetType() == other.ValueType => WidgetMetadata.ToId(member.ToString()),
            _ => null,
        };
        if (value is null || (other.Kind == PropertyKind.Enum && other.Descriptor.Options?.Contains(value) != true))
        {
            throw WidgetMetadata.Invalid(widgetType, $"property {property.Property.Name} has a [RequiredWhen] whose value {rule.Property} can't have");
        }

        return new PropertyRequirement(
            [other.Id],
            rule.Message ?? $"\"{property.Attribute.Label}\" is required when \"{other.Attribute.Label}\" is {(value == "true" ? "on" : value == "false" ? "off" : value)}.",
            rule.Recommendation ?? "Set it in the widget.")
        { Value = value };
    }

    private static PropertyRequirement Unless(Type widgetType, IReadOnlyList<PropertyMetadata> properties, PropertyMetadata property, RequiredUnlessAttribute rule)
    {
        var others = rule.Properties.Select(name => Named(widgetType, properties, name, "[RequiredUnless]", property)).ToList();
        return new PropertyRequirement(
            [.. others.Select(other => other.Id)],
            rule.Message ?? $"Set \"{property.Attribute.Label}\", or {Labels(others, " or ")}.",
            rule.Recommendation ?? "Set one of them in the widget.");
    }

    private static PropertyMetadata Named(Type widgetType, IReadOnlyList<PropertyMetadata> properties, string name, string rule, PropertyMetadata? self = null) =>
        properties.FirstOrDefault(property => property.Property.Name == name && property != self)
            ?? throw WidgetMetadata.Invalid(widgetType, $"has a {rule} that names {name}, which isn't {(self is null ? "a" : "another")} property of the widget");

    private static string Labels(IEnumerable<PropertyMetadata> properties, string between) => string.Join(between, properties.Select(property => $"\"{property.Attribute.Label}\""));
}
