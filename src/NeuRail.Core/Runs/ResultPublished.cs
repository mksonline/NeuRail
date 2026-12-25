namespace NeuRail.Core.Runs;

/// <summary>A widget has published a result for the run's output panel, such as a chart, or its main output when it shows its own result (DEC-160).</summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Title">The result's title, if the widget gave one.</param>
/// <param name="DataType">The result's data type id, which picks the output viewer, for example <c>text</c>.</param>
/// <param name="Value">The result. It is untrusted content: encode it when displaying it.</param>
public sealed record ResultPublished(string WidgetId, string? Title, string DataType, object? Value) : RunEvent;
