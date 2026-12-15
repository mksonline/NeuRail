namespace NeuRail.Core.Runs;

/// <summary>A widget has failed, which stops the run. Unexpected failures carry a generic message with a reference.</summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Message">What happened, written for the user.</param>
/// <param name="Recommendation">What the user can do about it, when there is something to do.</param>
public sealed record WidgetFailed(string WidgetId, string Message, string? Recommendation) : RunEvent;
