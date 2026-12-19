namespace NeuRail.Core.Runs;

/// <summary>A widget has started running.</summary>
/// <param name="WidgetId">The widget instance id.</param>
public sealed record WidgetStarted(string WidgetId) : RunEvent;
