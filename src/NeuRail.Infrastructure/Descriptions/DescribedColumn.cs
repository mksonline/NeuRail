using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>A column of a described table, file or sheet.</summary>
/// <param name="Name">Its name as the source writes it; for a file, as a read names it.</param>
/// <param name="Range">Its kind in an ontology's words, such as <c>decimal</c>; <see langword="null"/> for text.</param>
/// <param name="Key">Whether it is (part of) the declared primary key.</param>
/// <param name="Required">Whether it is declared not to be empty.</param>
/// <param name="Target">The table its declared foreign key points at.</param>
internal sealed record DescribedColumn(
    [property: JsonPropertyName("n")] string Name,
    [property: JsonPropertyName("r")] string? Range = null,
    [property: JsonPropertyName("k")] bool Key = false,
    [property: JsonPropertyName("q")] bool Required = false,
    [property: JsonPropertyName("t")] string? Target = null)
{
    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    /// <summary>Columns as they are stored.</summary>
    /// <param name="columns">The columns.</param>
    /// <returns>The JSON.</returns>
    public static string Write(IEnumerable<DescribedColumn> columns) => JsonSerializer.Serialize(columns, Compact);

    /// <summary>Reads stored columns.</summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The columns.</returns>
    public static IReadOnlyList<DescribedColumn> Read(string json) => JsonSerializer.Deserialize<List<DescribedColumn>>(json, Compact) ?? [];
}
