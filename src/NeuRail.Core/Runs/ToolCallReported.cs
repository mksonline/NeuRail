using NeuRail.Core.Widgets;

namespace NeuRail.Core.Runs;

/// <summary>A widget's model called a tool (R7.8): sent when the call starts and again when it ends, as it happens.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Call">The call, its texts cut, redacted and masked.</param>
public sealed record ToolCallReported(string WidgetId, ToolCallEntry Call) : RunEvent;
