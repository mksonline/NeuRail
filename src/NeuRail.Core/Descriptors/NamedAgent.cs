namespace NeuRail.Core.Descriptors;

/// <summary>An agent of the project that a widget names in one of its properties, from <see cref="WidgetDescriptor.NamedAgents"/>.</summary>
/// <param name="Name">The agent's name, as it is written in the widget.</param>
/// <param name="PropertyId">The property that names it, which is also its path under the widget's <c>properties</c>.</param>
public sealed record NamedAgent(string Name, string PropertyId);
