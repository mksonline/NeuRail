using System.Text.Json;
using System.Text.Json.Serialization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>What people said about one table or file and its columns, as <c>SourceEdit.Edits</c> holds it.</summary>
internal sealed record SourceEdits
{
    /// <summary>A person confirmed it.</summary>
    public const string Confirmed = OntologyAnnotations.Confirmed;

    /// <summary>A person hid it.</summary>
    public const string Hidden = "hidden";

    private static readonly JsonSerializerOptions Compact = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>No edits.</summary>
    public static SourceEdits None { get; } = new();

    /// <summary>A better name for its thing; <see langword="null"/> to keep NeuRail's.</summary>
    public string? Name { get; init; }

    /// <summary>Other words for it; <see langword="null"/> when nobody gave any.</summary>
    public IReadOnlyList<string>? Aliases { get; init; }

    /// <summary>What it is.</summary>
    public string? Description { get; init; }

    /// <summary><see cref="Confirmed"/>, <see cref="Hidden"/>, or <see langword="null"/>.</summary>
    public string? Status { get; init; }

    /// <summary>Where its source was when it was saved (<see cref="SourcePlace"/>).</summary>
    public string? Place { get; init; }

    /// <summary>The edits of its columns, by their names exactly as the source writes them.</summary>
    public IReadOnlyDictionary<string, ColumnEdit> Columns { get; init; } = new Dictionary<string, ColumnEdit>(StringComparer.Ordinal);

    /// <summary>Whether nobody said anything.</summary>
    [JsonIgnore]
    public bool IsEmpty => Name is null && Aliases is null && Description is null && Status is null && Columns.Count == 0;

    /// <summary>The columns a person marked Confidential, which counts in every read.</summary>
    [JsonIgnore]
    public IEnumerable<string> Raised => Columns.Where(column => column.Value.Label == Sensitivity.Confidential).Select(column => column.Key);

    /// <summary>The columns a person said may be shown.</summary>
    [JsonIgnore]
    public IEnumerable<string> Lowered => Columns.Where(column => column.Value.Label < Sensitivity.Confidential).Select(column => column.Key);

    /// <summary>
    /// The edits as a person has now seen them against the source: no reminder comes back until it changes again
    /// (<see cref="SourceReview"/>).
    /// </summary>
    /// <param name="now">The structure of the source now.</param>
    /// <param name="place">Where it is now.</param>
    /// <returns>The edits.</returns>
    public SourceEdits Reviewed(SourceStructure now, string place)
    {
        var kinds = SourceReview.KindsOf(now);
        return this with
        {
            Place = place,
            Columns = Columns.ToDictionary(
                column => column.Key,
                column => kinds.TryGetValue(column.Key, out var kind) ? column.Value with { Kind = kind, IsGone = null } : column.Value with { IsGone = true },
                StringComparer.Ordinal),
        };
    }

    /// <summary>Reads the stored text.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The edits.</returns>
    public static SourceEdits Read(string json)
    {
        var read = JsonSerializer.Deserialize<SourceEdits>(json, Compact) ?? None;
        return read with { Columns = new Dictionary<string, ColumnEdit>(read.Columns, StringComparer.Ordinal) };
    }

    /// <summary>The text to store.</summary>
    /// <returns>The JSON.</returns>
    public string Write() => JsonSerializer.Serialize(this, Compact);
}

/// <summary>What people said about one column.</summary>
internal sealed record ColumnEdit
{
    /// <summary>A better name for its detail.</summary>
    public string? Name { get; init; }

    /// <summary>Other words for it.</summary>
    public IReadOnlyList<string>? Aliases { get; init; }

    /// <summary>What it is.</summary>
    public string? Description { get; init; }

    /// <summary><see cref="SourceEdits.Confirmed"/>, <see cref="SourceEdits.Hidden"/>, or <see langword="null"/>.</summary>
    public string? Status { get; init; }

    /// <summary>The tag a person gave it: Confidential, or lower with a <see cref="Reason"/>.</summary>
    public Sensitivity? Label { get; init; }

    /// <summary>The tag it had when it was lowered.</summary>
    public Sensitivity? From { get; init; }

    /// <summary>Why it may be shown.</summary>
    public string? Reason { get; init; }

    /// <summary>Its kind when it was saved (<see cref="DescribedColumn.Range"/>); <see langword="null"/> for text.</summary>
    public string? Kind { get; init; }

    /// <summary>Whether a person has seen that its column is gone; <see langword="null"/> while it is there.</summary>
    public bool? IsGone { get; init; }

    /// <summary>Whether nothing is left of it.</summary>
    [JsonIgnore]
    public bool IsEmpty => Name is null && Aliases is null && Description is null && Status is null && Label is null;
}
