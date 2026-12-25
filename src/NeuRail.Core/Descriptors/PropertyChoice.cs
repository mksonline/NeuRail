namespace NeuRail.Core.Descriptors;

/// <summary>Two ways to set a widget up of which only one may be used (<see cref="Widgets.OneOfAttribute"/>, R7.15).</summary>
/// <param name="Property">The property that is the one way, by id.</param>
/// <param name="Others">The properties that together are the other way, by id.</param>
/// <param name="Message">What the user reads when both ways are used.</param>
/// <param name="Recommendation">What to do about it.</param>
public sealed record PropertyChoice(string Property, IReadOnlyList<string> Others, string Message, string? Recommendation = null);
