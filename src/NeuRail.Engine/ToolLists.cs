using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>What follows for a run from a widget that lists tools its model may call (R7.6).</summary>
public static class ToolLists
{
    /// <summary>
    /// Whether a node may ask before it does something (R7.7): its widget has a list of tools (<see cref="Editors.Tools"/>),
    /// and the node names at least one. The host then gives the run somebody to ask, and the engine gives the step the
    /// time of a loop (<see cref="EngineOptions.ToolLoopTimeoutSeconds"/>).
    /// </summary>
    /// <param name="descriptor">The node's widget.</param>
    /// <param name="properties">The node's property values.</param>
    /// <returns><see langword="true"/> when a list of tools names at least one.</returns>
    public static bool MayAsk(this WidgetDescriptor descriptor, JsonObject? properties)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.NamedTools(properties).Any(tool => descriptor.Properties.Any(property => property.Id == tool.PropertyId && property.Editor == Editors.Tools));
    }

    /// <summary>
    /// Whether a node of this widget may ask before a call: it lists a tool itself, or an agent it names does (DEC-172).
    /// </summary>
    /// <param name="descriptor">The widget.</param>
    /// <param name="properties">The node's property values.</param>
    /// <param name="agents">The project's agents; none when <see langword="null"/>.</param>
    /// <returns>Whether a model of the node may call a tool.</returns>
    public static bool MayAsk(this WidgetDescriptor descriptor, JsonObject? properties, IReadOnlyList<AgentDefinition>? agents) =>
        descriptor.MayAsk(properties) || descriptor.NamedAgents(properties).Any(named => AgentDefinition.Find(agents, named.Name) is { HasTools: true });
}
