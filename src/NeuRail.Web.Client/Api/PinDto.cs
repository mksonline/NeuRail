namespace NeuRail.Web.Client.Api;

/// <summary>Sample data pinned on a widget's output port (R3.24, DEC-091), as the editor lists it.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="PortId">The output port.</param>
/// <param name="DataType"><c>text</c> or <c>table</c>.</param>
/// <param name="Preview">The start of the pinned value as stored (masked), for the card and the inspector.</param>
public sealed record PinDto(string WidgetId, string PortId, string DataType, string Preview);

/// <summary>Sample data to pin on an output port (DEC-091): text for a text port, or CSV (first line names the columns) for a table port.</summary>
/// <param name="DataType"><c>text</c> or <c>table</c>; it must be the port's type.</param>
/// <param name="Value">The text, or the CSV.</param>
public sealed record PinInputDto(string DataType, string Value);
