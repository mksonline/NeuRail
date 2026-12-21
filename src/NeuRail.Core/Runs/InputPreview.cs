namespace NeuRail.Core.Runs;

/// <summary>A short text preview of one value a widget received through a link, shown in the Step Inspector.</summary>
/// <param name="PortId">The input port id, for example <c>prompt</c>.</param>
/// <param name="Name">The named input ("+ input") the link feeds, or <see langword="null"/> for a plain link.</param>
/// <param name="FromWidgetId">The widget the value came from.</param>
/// <param name="FromPortId">The output port the value came from.</param>
/// <param name="DataType">The value's data type id as the input receives it, for example <c>text</c>.</param>
/// <param name="Size">The value's length in characters as text.</param>
/// <param name="Text">
/// The value as text, redacted and ending in "…" when it was shortened. It is untrusted content: encode it when
/// displaying it.
/// </param>
public sealed record InputPreview(string PortId, string? Name, string FromWidgetId, string FromPortId, string DataType, int Size, string Text);
