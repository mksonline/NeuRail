namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The accent colour of each widget category on the cards and in the panel, and of each data type on the ports
/// (R1.27). Unknown categories and types get a neutral colour.
/// </summary>
public static class CategoryColors
{
    private const string Neutral = "#78909C";

    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Inputs"] = "#1E88E5",
        ["Loaders"] = "#00897B",
        ["Prompts"] = "#8E24AA",
        ["Models"] = "#F4511E",
        ["Outputs"] = "#43A047",
        ["Tools"] = "#6D4C41",
        ["Logic"] = "#3949AB",
        ["Data"] = "#00838F",
        ["Numbers"] = "#C0CA33",
        ["Flow"] = "#5E35B1",
        ["Media"] = "#D81B60",
    };

    private static readonly Dictionary<string, string> DataTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["text"] = "#1E88E5",
        ["documents"] = "#00897B",
        ["knowledge"] = "#6D4C41",
        ["answer"] = "#8E24AA",
        ["table"] = "#00838F",
        ["chart"] = "#C62828",
    };

    /// <summary>Gets a category's colour.</summary>
    /// <param name="category">The category, such as Inputs.</param>
    /// <returns>A CSS colour.</returns>
    public static string Of(string? category) => category is not null && Categories.TryGetValue(category, out var colour) ? colour : Neutral;

    /// <summary>Gets a data type's colour, for ports.</summary>
    /// <param name="dataType">The data type id, such as <c>text</c>.</param>
    /// <returns>A CSS colour.</returns>
    public static string OfDataType(string? dataType) => dataType is not null && DataTypes.TryGetValue(dataType, out var colour) ? colour : Neutral;

    /// <summary>Gets the order categories are listed in: the built-in ones first, the rest by name.</summary>
    /// <param name="category">The category.</param>
    /// <returns>A sort key.</returns>
    public static string SortKey(string category) =>
        Categories.Keys.ToList().IndexOf(category) is var index and >= 0 ? $"{index:D2}" : $"99{category}";
}
