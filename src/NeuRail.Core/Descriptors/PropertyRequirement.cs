using System.Text.Json.Serialization;

namespace NeuRail.Core.Descriptors;

/// <summary>When a property needs a value, by other properties of its widget (R7.15, DEC-148).</summary>
/// <param name="Properties">The other properties, by id.</param>
/// <param name="Message">What the user reads when the value is missing.</param>
/// <param name="Recommendation">What to do about it.</param>
public sealed record PropertyRequirement(IReadOnlyList<string> Properties, string Message, string? Recommendation = null)
{
    /// <summary>The value of the other property that makes this one required; <see langword="null"/> when any value counts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Value { get; init; }
}
