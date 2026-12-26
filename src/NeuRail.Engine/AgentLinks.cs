using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;

namespace NeuRail.Engine;

/// <summary>An agent that reaches a widget by link, and where the workflow names it.</summary>
/// <param name="Name">The agent's name.</param>
/// <param name="WidgetId">The widget that names it: an Agent card.</param>
/// <param name="PropertyId">The property of that widget that holds the name.</param>
public sealed record LinkedAgent(string Name, string WidgetId, string PropertyId);

/// <summary>
/// The agents that work at a widget without being named by it (DEC-173): an Agent card gives its agent to a Hub by a
/// link, and the Hub gives it to every output linked to it. Whoever asks what a widget's agent may do, such as call a
/// tool, wait for an approval or send content to an assistant, asks for these agents too.
/// </summary>
public static class AgentLinks
{
    /// <summary>The agents that reach each widget of a workflow through links that carry an agent or a Hub.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="catalog">The widgets it may use.</param>
    /// <returns>
    /// The agents by the id of the widget they reach, each once, in the order of the widgets that name them. A widget no
    /// agent reaches has no entry. The agents a widget names itself aren't among its own.
    /// </returns>
    public static IReadOnlyDictionary<string, IReadOnlyList<LinkedAgent>> Of(WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(catalog);
        var nodes = new Dictionary<string, WidgetNode>(StringComparer.Ordinal);
        foreach (var node in workflow.Widgets)
        {
            nodes.TryAdd(node.Id, node);
        }

        // The links that carry an agent on: from an output of type agent or hub.
        var carries = workflow.Links.Select(link => Carried(link, nodes, catalog)).OfType<(string From, string To)>().ToList();

        var reached = new Dictionary<string, List<LinkedAgent>>(StringComparer.Ordinal);
        if (carries.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<LinkedAgent>>(StringComparer.Ordinal);
        }

        // From each widget that names an agent and gives it on, along the links; a widget is passed once per agent, so a
        // loop of links ends.
        foreach (var node in workflow.Widgets)
        {
            if (!catalog.TryGetDescriptor(node.Type, out var descriptor) || !carries.Exists(link => link.From == node.Id))
            {
                continue;
            }

            foreach (var named in descriptor.NamedAgents(node.Properties))
            {
                var agent = new LinkedAgent(named.Name.Trim(), node.Id, named.PropertyId);
                var queue = new Queue<string>([node.Id]);
                var seen = new HashSet<string>(StringComparer.Ordinal) { node.Id };
                while (queue.TryDequeue(out var at))
                {
                    foreach (var (_, to) in carries.Where(link => link.From == at))
                    {
                        if (!seen.Add(to))
                        {
                            continue;
                        }

                        if (!reached.TryGetValue(to, out var agents))
                        {
                            reached[to] = agents = [];
                        }

                        if (!agents.Exists(each => each.WidgetId == agent.WidgetId && each.PropertyId == agent.PropertyId))
                        {
                            agents.Add(agent);
                        }

                        queue.Enqueue(to);
                    }
                }
            }
        }

        return reached.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<LinkedAgent>)pair.Value, StringComparer.Ordinal);
    }

    // The two widgets of a link that carries an agent on, or null for a link that carries something else or leads nowhere.
    private static (string From, string To)? Carried(Link link, Dictionary<string, WidgetNode> nodes, IWidgetCatalog catalog) =>
        PortAddress.TryParse(link.From, out var from) && PortAddress.TryParse(link.To, out var to)
            && nodes.TryGetValue(from.WidgetId, out var source) && nodes.ContainsKey(to.WidgetId)
            && catalog.TryGetDescriptor(source.Type, out var descriptor)
            && descriptor.OutputsOf(source.Properties).FirstOrDefault(port => port.Id == from.PortId) is { } port
            && (port.DataType == BuiltInDataTypes.Agent.Id || port.DataType == BuiltInDataTypes.Hub.Id)
            ? (from.WidgetId, to.WidgetId)
            : null;

    /// <summary>
    /// Whether an agent that reaches a widget by link works there, calling its model with what the widget gets: the
    /// widget takes a Hub, or it is a Hub that answers. A Hub answers unless its Hub output or its rows are linked and
    /// its answer is neither linked nor asked for as a result: then it only passes on what is linked, or joins the
    /// linked tables itself (R10.19), and calls no model. This is the widget's own rule seen from the workflow, and errs
    /// towards "works": a Hub with nothing after it counts even when it has no Brief.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="node">The widget's node.</param>
    /// <param name="descriptor">The widget.</param>
    /// <returns>Whether the node lets a linked agent work.</returns>
    public static bool WorksAt(WorkflowDocument workflow, WidgetNode node, Core.Descriptors.WidgetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.Inputs.Any(port => port.DataType == BuiltInDataTypes.Hub.Id))
        {
            return true;
        }

        var outputs = descriptor.OutputsOf(node.Properties);
        if (!outputs.Any(port => port.DataType == BuiltInDataTypes.Hub.Id))
        {
            return false;
        }

        // What a Hub gives without its agent: what is linked, by name, and the linked tables' rows.
        static bool NeedsNoAgent(Core.Descriptors.PortDescriptor port) => port.DataType == BuiltInDataTypes.Hub.Id || port.DataType == BuiltInDataTypes.Table.Id;
        bool IsLinked(string port) => workflow.Links.Any(link => PortAddress.TryParse(link.From, out var from) && from.WidgetId == node.Id && from.PortId == port);
        return !outputs.Any(port => NeedsNoAgent(port) && IsLinked(port.Id))
            || outputs.Any(port => !NeedsNoAgent(port) && IsLinked(port.Id))
            || Core.Descriptors.ShownResults.Of(descriptor, node.Properties, node.Result, IsLinked, insideFrame: true).Any(shown => !NeedsNoAgent(shown.Port));
    }

    /// <summary>Whether an agent that reaches a widget by link lists a tool, so the widget's step may ask before a call (R7.7).</summary>
    /// <param name="linked">The agents that reach the widget; none when <see langword="null"/>.</param>
    /// <param name="agents">The project's agents.</param>
    /// <returns>Whether one of them may call a tool.</returns>
    public static bool MayAsk(IReadOnlyList<LinkedAgent>? linked, IReadOnlyList<AgentDefinition>? agents) =>
        linked is not null && linked.Any(agent => AgentDefinition.Find(agents, agent.Name) is { HasTools: true });
}
