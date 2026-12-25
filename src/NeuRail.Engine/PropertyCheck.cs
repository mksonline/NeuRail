using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// Binds a widget's properties and checks them the way a save does: values that can't be read, the widget's own rules,
/// and reference syntax. Used by analysis and by <i>Continue with my edits</i> (DEC-091), so both refuse the same values.
/// </summary>
internal static class PropertyCheck
{
    /// <summary>Binds <paramref name="properties"/> onto <paramref name="widget"/> and returns what is wrong with them.</summary>
    /// <param name="widget">A widget of the descriptor's type, freshly created.</param>
    /// <param name="descriptor">Its descriptor.</param>
    /// <param name="properties">The properties.</param>
    /// <returns>The issues, their paths relative to the properties (a property id), or <see langword="null"/> for the widget.</returns>
    public static List<ValidationIssue> Bind(WidgetBase widget, WidgetDescriptor descriptor, JsonObject? properties)
    {
        var binding = WidgetPropertyBinder.Bind(widget, properties);

        // A value that couldn't be read keeps its default; don't also report that default as missing or out of range.
        var unreadable = binding.Where(issue => issue.Severity == IssueSeverity.Error).Select(issue => issue.Path).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. binding,
            .. WidgetValidator.Validate(widget).Where(issue => !unreadable.Contains(issue.Path)).Select(issue => OfThisWidget(issue, descriptor)),
            .. descriptor.Properties.Select(property => ReferenceRules.Check(property, properties?[property.Id])).OfType<ValidationIssue>(),
        ];
    }

    // A widget speaks for itself only: its issue is placed by its path, and its fix sets one of its own properties.
    private static ValidationIssue OfThisWidget(ValidationIssue issue, WidgetDescriptor descriptor) => issue with
    {
        Target = null,
        Fix = issue.Fix is { } fix && descriptor.Properties.Any(property => property.Id == fix.Property) ? fix with { WidgetId = string.Empty } : null,
    };

    /// <summary>A fresh widget of the descriptor's type with <paramref name="properties"/> bound, and the errors in them.</summary>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="descriptor">The widget's descriptor.</param>
    /// <param name="properties">The properties.</param>
    /// <returns>The bound widget and the errors; no errors means the properties may be used.</returns>
    public static (WidgetBase Widget, IReadOnlyList<ValidationIssue> Errors) Fresh(IWidgetCatalog catalog, WidgetDescriptor descriptor, JsonObject properties)
    {
        var widget = catalog.Create(descriptor.TypeId);
        var errors = Bind(widget, descriptor, properties).Where(issue => issue.Severity == IssueSeverity.Error).ToList();
        return (widget, errors);
    }
}
