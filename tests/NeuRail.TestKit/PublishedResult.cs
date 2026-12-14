namespace NeuRail.TestKit;

/// <summary>A result a widget published with <c>IWidgetContext.Publish</c>.</summary>
/// <param name="Value">The published value.</param>
/// <param name="Title">The optional title.</param>
public sealed record PublishedResult(object? Value, string? Title);
