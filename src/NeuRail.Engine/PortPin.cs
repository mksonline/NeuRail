namespace NeuRail.Engine;

/// <summary>
/// Sample data pinned on one output port (R3.24, DEC-091): editor runs that use pins take it instead of running the
/// widget. Pins live outside the workflow JSON, so they are never exported.
/// </summary>
/// <param name="WidgetId">The widget whose output is pinned.</param>
/// <param name="PortId">The output port.</param>
/// <param name="Value">The value: a <see cref="string"/> for a text port or a <see cref="Core.Data.Table"/> for a table port, already masked.</param>
public sealed record PortPin(string WidgetId, string PortId, object Value);
