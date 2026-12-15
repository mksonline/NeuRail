namespace NeuRail.Core.Runs;

/// <summary>A widget didn't run because a widget it depends on failed or was skipped.</summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Reason">Why it was skipped, written for the user.</param>
public sealed record WidgetSkipped(string WidgetId, string Reason) : RunEvent;
