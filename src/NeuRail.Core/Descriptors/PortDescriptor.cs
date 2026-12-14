namespace NeuRail.Core.Descriptors;

/// <summary>A port as the UI sees it.</summary>
/// <param name="Id">The port id, for example <c>prompt</c>.</param>
/// <param name="Label">The label shown next to the port.</param>
/// <param name="DataType">The data type id, for example <c>text</c>; it colours the port and decides which links fit.</param>
/// <param name="Required">For inputs: whether the widget needs a value to run. Always <see langword="false"/> for outputs.</param>
/// <param name="Multiple">For inputs: whether several links are accepted. Always <see langword="false"/> for outputs.</param>
/// <param name="Description">An optional tooltip.</param>
public sealed record PortDescriptor(string Id, string Label, string DataType, bool Required, bool Multiple, string? Description);
