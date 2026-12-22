namespace NeuRail.Core.Descriptors;

/// <summary>
/// The order of the widget panel's categories (R4.20, DEC-121): the order a flow is built in, so Start's category
/// leads. A category that isn't listed, such as a package's own, comes after these, by name.
/// </summary>
public static class WidgetCategories
{
    /// <summary>The built-in categories, in panel order.</summary>
    public static IReadOnlyList<string> Ordered { get; } =
        ["Flow", "Inputs", "Loaders", "Data", "Prompts", "Models", "Numbers", "Logic", "Tools", "Outputs", "Media"];

    /// <summary>The place of a category in the panel.</summary>
    /// <param name="category">The category; case doesn't matter.</param>
    /// <returns>Its index in <see cref="Ordered"/>, or the count of <see cref="Ordered"/> for a category that isn't listed.</returns>
    public static int OrderOf(string? category)
    {
        for (var index = 0; index < Ordered.Count; index++)
        {
            if (string.Equals(Ordered[index], category, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return Ordered.Count;
    }
}
