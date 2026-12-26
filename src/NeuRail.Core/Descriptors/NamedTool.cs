namespace NeuRail.Core.Descriptors;

/// <summary>A workspace tool that a widget names in one of its properties, from <see cref="WidgetDescriptor.NamedTools(System.Text.Json.Nodes.JsonObject?)"/>.</summary>
/// <param name="Name">The tool's name, as it is written in the widget.</param>
/// <param name="PropertyId">The property that names it.</param>
/// <param name="Path">Where it is written, under the widget's <c>properties</c>, for an issue's path.</param>
public sealed record NamedTool(string Name, string PropertyId, string Path);
