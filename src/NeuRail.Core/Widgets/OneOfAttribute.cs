namespace NeuRail.Core.Widgets;

/// <summary>
/// Declares two ways to set a widget up of which only one may be used (R7.15, DEC-148), such as an assistant, or a connection
/// and a model. When both are set, each side shows the error (FCH3003) with a fix that clears it. Add
/// <see cref="RequiredUnlessAttribute"/> to the properties when one of the ways must be used.
/// </summary>
/// <param name="property">The C# name of the property that is the one way.</param>
/// <param name="others">The C# names of the properties that together are the other way.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class OneOfAttribute(string property, params string[] others) : Attribute
{
    /// <summary>The property that is the one way.</summary>
    public string Property { get; } = property;

    /// <summary>The properties that together are the other way.</summary>
    public IReadOnlyList<string> Others { get; } = others;

    /// <summary>What the user reads when both ways are used; empty for a sentence made from the labels.</summary>
    public string? Message { get; set; }

    /// <summary>What to do about it.</summary>
    public string? Recommendation { get; set; }
}
