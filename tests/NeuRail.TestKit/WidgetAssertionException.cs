namespace NeuRail.TestKit;

/// <summary>Thrown by <see cref="WidgetAssert"/> when a check fails; any test framework reports it as a failure.</summary>
/// <param name="message">What failed and why.</param>
public sealed class WidgetAssertionException(string message) : Exception(message);
