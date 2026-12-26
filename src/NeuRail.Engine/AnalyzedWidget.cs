using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>A widget instance of a workflow whose type is known: its node, descriptor, configured widget and links.</summary>
/// <param name="index">The node's position in the workflow's widget list.</param>
/// <param name="node">The node from the workflow.</param>
/// <param name="descriptor">The widget type's descriptor.</param>
/// <param name="widget">A new widget with the node's properties bound.</param>
internal sealed class AnalyzedWidget(int index, WidgetNode node, WidgetDescriptor descriptor, WidgetBase widget)
{
    /// <summary>The node's position in the workflow's widget list; it breaks ties in the run order.</summary>
    public int Index { get; } = index;

    /// <summary>The widget instance id.</summary>
    public string Id { get; } = node.Id;

    /// <summary>The node from the workflow: its properties, version and input settings.</summary>
    public WidgetNode Node { get; private set; } = node;

    /// <summary>The label to show: the node's label, else the widget's name.</summary>
    public string Label => string.IsNullOrWhiteSpace(Node.Label) ? Descriptor.Name : Node.Label;

    /// <summary>The settings of an input that takes several links; the defaults when the node has none.</summary>
    /// <param name="portId">The input port id.</param>
    /// <returns>The input's settings.</returns>
    public InputSettings InputSettings(string portId) =>
        Node.Inputs?.GetValueOrDefault(portId) ?? DefaultInputSettings;

    private static readonly InputSettings DefaultInputSettings = new();

    private IReadOnlyList<PortDescriptor>? _outputs;

    /// <summary>The widget type's descriptor.</summary>
    public WidgetDescriptor Descriptor { get; } = descriptor;

    /// <summary>The node's outputs: its type's, and one per variable of a widget whose outputs follow them (R9.10).</summary>
    public IReadOnlyList<PortDescriptor> Outputs => _outputs ??= Descriptor.OutputsOf(Node.Properties);

    /// <summary>The configured widget that runs.</summary>
    public WidgetBase Widget { get; private set; } = widget;

    /// <summary>
    /// Takes the properties given at a pause before this widget (<i>Continue with my edits</i>, DEC-091): the node gets
    /// them, and the widget instance is one they were bound to and checked on, so a property removed in the edit is back
    /// at its default.
    /// </summary>
    /// <param name="properties">The widget's whole new properties.</param>
    /// <param name="bound">A fresh widget of this type with <paramref name="properties"/> bound.</param>
    public void Edit(System.Text.Json.Nodes.JsonObject properties, WidgetBase bound)
    {
        Node = Node with { Properties = properties };
        _outputs = null;
        Widget = bound;
    }

    /// <summary>The resolved links into this widget, in link order.</summary>
    public List<ResolvedLink> Incoming { get; } = [];

    /// <summary>
    /// The names of the agents that reach this widget by link (DEC-173, as <see cref="AgentLinks"/> finds them in a
    /// document): an Agent card gives its agent to a Hub, and the Hub to its outputs. Read from the nodes as they are
    /// now, so an edit at a pause counts.
    /// </summary>
    /// <returns>The names, each once.</returns>
    public IReadOnlyList<string> LinkedAgents() => [.. Linked([this]).Distinct(StringComparer.OrdinalIgnoreCase)];

    private IEnumerable<string> Linked(HashSet<AnalyzedWidget> seen)
    {
        foreach (var link in Incoming)
        {
            if ((link.FromPort.DataType != Core.Data.BuiltInDataTypes.Agent.Id && link.FromPort.DataType != Core.Data.BuiltInDataTypes.Hub.Id) || !seen.Add(link.From))
            {
                continue;
            }

            foreach (var named in link.From.Descriptor.NamedAgents(link.From.Node.Properties))
            {
                yield return named.Name.Trim();
            }

            foreach (var name in link.From.Linked(seen))
            {
                yield return name;
            }
        }
    }

    /// <summary>The resolved links out of this widget, in link order.</summary>
    public List<ResolvedLink> Outgoing { get; } = [];

    /// <summary>The outputs the widget shows as results of the run (R9.4), by the rule the editor shows on its card.</summary>
    public IReadOnlyList<ShownResult> Shown =>
        ShownResults.Of(Descriptor, Node.Properties, Node.Result, port => Outgoing.Any(link => link.FromPort.Id == port), Frame is not null);

    /// <summary>The frame this widget is inside, or <see langword="null"/> (DEC-074).</summary>
    public FrameInfo? Frame { get; set; }

    /// <summary>The frame this widget owns and runs, or <see langword="null"/> (DEC-074).</summary>
    public FrameInfo? OwnedFrame { get; set; }

    /// <summary>
    /// The links the widget waits for in the outer run order: its own incoming links, and for a frame's owner also the
    /// links from outside into its members, minus the frame's inner links (the item and the loop-back).
    /// </summary>
    public IEnumerable<ResolvedLink> OuterIncoming => OwnedFrame is { } frame
        ? Incoming.Concat(frame.Members.SelectMany(member => member.Incoming)).Where(link => !frame.IsInner(link))
        : Incoming;
}
