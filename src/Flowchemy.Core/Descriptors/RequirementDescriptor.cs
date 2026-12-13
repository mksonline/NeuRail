namespace Flowchemy.Core.Descriptors;

/// <summary>An external component a widget needs, from its <see cref="Widgets.RequiresAttribute"/> (R1.54, DEC-051).</summary>
/// <param name="Component">The component's id, for example <c>ocr</c>.</param>
/// <param name="MinVersion">The lowest version that works, or <see langword="null"/> for any.</param>
/// <param name="Purpose">What the widget uses it for.</param>
/// <param name="Alternative">What the user can do without it.</param>
/// <param name="Optional">Whether the widget still runs without it.</param>
public sealed record RequirementDescriptor(string Component, string? MinVersion, string? Purpose, string? Alternative, bool Optional);
