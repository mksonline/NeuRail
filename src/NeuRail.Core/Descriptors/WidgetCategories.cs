namespace NeuRail.Core.Descriptors;

/// <summary>
/// The widget panel's groups (R9.13, DEC-159): Gather, Think, Shape and Steer, in the order a flow is built in. A
/// category that isn't one of them, such as a package's own, comes after these, by name.
/// </summary>
public static class WidgetCategories
{
    /// <summary>What brings data and values in, and sums it.</summary>
    public const string Gather = "Gather";

    /// <summary>What a model does.</summary>
    public const string Think = "Think";

    /// <summary>What makes something to look at, send or keep.</summary>
    public const string Shape = "Shape";

    /// <summary>What decides, repeats and acts outside the workflow.</summary>
    public const string Steer = "Steer";

    private static readonly string[] Hints =
        ["Bring in what you know", "Put AI to work", "Turn it into what you need", "Decide, repeat and reach out"];

    /// <summary>The built-in categories, in panel order.</summary>
    public static IReadOnlyList<string> Ordered { get; } = [Gather, Think, Shape, Steer];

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

    /// <summary>The line the panel shows under a category's name.</summary>
    /// <param name="category">The category; case doesn't matter.</param>
    /// <returns>The line, or <see langword="null"/> for a category that isn't listed.</returns>
    public static string? HintOf(string? category) => OrderOf(category) is var order && order < Hints.Length ? Hints[order] : null;
}
