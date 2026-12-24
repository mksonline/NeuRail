namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares that a property needs a value unless another one has any (R7.15, DEC-148), such as LLM Chat's connection when no
/// assistant is chosen. The editor shows it while typing and the server checks it (FCH3004).
/// </summary>
/// <param name="property">The other property's C# name.</param>
/// <param name="others">More properties of which any one is enough.</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RequiredUnlessAttribute(string property, params string[] others) : Attribute
{
    /// <summary>The C# names of the properties of which any one is enough.</summary>
    public IReadOnlyList<string> Properties { get; } = [property, .. others];

    /// <summary>What the user reads when the value is missing; empty for a sentence made from the labels.</summary>
    public string? Message { get; set; }

    /// <summary>What to do about it.</summary>
    public string? Recommendation { get; set; }
}
