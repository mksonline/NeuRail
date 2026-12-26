using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Models;

/// <summary>What the upgrades to the Hub share (R10.13, DEC-173): the Agent card that gives a Hub its agent, and ports that got another name.</summary>
internal static class HubUpgrades
{
    /// <summary>How far left of a widget the card or Hub added for it stands.</summary>
    public const double Offset = 320;

    /// <summary>The property that named the agent before the Hub.</summary>
    public const string AgentProperty = "agent";

    /// <summary>
    /// Links an Agent card for <paramref name="agent"/> to the Hub's Agent input: a card of the workflow that gives that
    /// agent already and stands in no frame, else a new one to the left of <paramref name="near"/>.
    /// </summary>
    /// <param name="workflow">The workflow, with the Hub in it.</param>
    /// <param name="near">The widget the card is for.</param>
    /// <param name="hubId">The Hub's id.</param>
    /// <param name="agent">The agent's name; empty when the widget named none.</param>
    /// <returns>The workflow with the card and its link, and the card's id; the workflow as it was and <see langword="null"/> when no agent is named.</returns>
    public static (WorkflowDocument Workflow, string? Card) LinkAgent(WorkflowDocument workflow, WidgetNode near, string hubId, string agent)
    {
        if (agent.Length == 0)
        {
            return (workflow, null);
        }

        var card = workflow.Widgets.FirstOrDefault(each => each.Type == AgentWidget.TypeId && each.Version == 2
            && string.Equals(each.Text(AgentProperty), agent, StringComparison.OrdinalIgnoreCase) && !workflow.HoldsInFrame(each.Id));
        var widgets = workflow.Widgets.ToList();
        if (card is null)
        {
            card = new WidgetNode
            {
                Id = WorkflowEdits.FreeId(workflow, near.Id + "-agent"),
                Type = AgentWidget.TypeId,
                Version = 2,
                Position = new Position(Math.Max(0, near.Position.X - Offset), Math.Max(0, near.Position.Y - (Offset / 2))),
                Properties = new() { [AgentProperty] = agent },
            };
            widgets.Add(card);
        }

        return (workflow with { Widgets = widgets, Links = [.. workflow.Links, new Link($"{card.Id}.out", $"{hubId}.agent")] }, card.Id);
    }

    /// <summary>
    /// Puts a Hub before a widget that named its agent in a property (DEC-173, DEC-174): the Hub takes the inputs that
    /// are a Hub's now, an Agent card gives the Hub the agent, the Hub is linked to the widget's Hub input, and the
    /// property goes.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="node">The widget.</param>
    /// <param name="moved">The widget's inputs that are the Hub's now: the Hub's port id by the widget's.</param>
    /// <returns>The workflow, the Hub, the Agent card's id (none when the widget named no agent) and the agent's name.</returns>
    public static (WorkflowDocument Workflow, WidgetNode Hub, string? Card, string? Agent) HubBefore(WorkflowDocument workflow, WidgetNode node, IReadOnlyDictionary<string, string> moved)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var agent = node.Text(AgentProperty);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        properties.Remove(AgentProperty);
        var hub = new WidgetNode
        {
            Id = WorkflowEdits.FreeId(workflow, node.Id + "-hub"),
            Type = HubWidget.TypeId,
            Version = 1,
            Position = new Position(Math.Max(0, node.Position.X - Offset), node.Position.Y),
            Inputs = Inputs(node.Inputs, moved, named: true),
        };
        var kept = node with { Properties = properties, Inputs = Inputs(node.Inputs, moved, named: false) };
        var links = workflow.Links.Select(link => link with { To = Renamed(link.To, node.Id, moved, hub.Id) }).Append(new Link($"{hub.Id}.hub", $"{node.Id}.hub"));
        var upgraded = workflow.With(kept) with
        {
            Widgets = [.. workflow.Widgets.Select(each => each.Id == node.Id ? kept : each), hub],
            Links = [.. links],

            // The Hub stands where the widget stands: in its frame, if it is in one, so what is linked from inside still reaches it.
            Frames = workflow.Frames is null ? null : [.. workflow.Frames.Select(frame => frame.Widgets.Contains(node.Id) ? frame with { Widgets = [.. frame.Widgets, hub.Id] } : frame)],
        };
        var (linked, card) = LinkAgent(upgraded, hub, hub.Id, agent);
        return (linked, hub, card, agent);
    }

    /// <summary>A link whose end at <paramref name="id"/> names a port that got another name, or moved to another widget.</summary>
    /// <param name="end">The link's end, <c>widget.port</c>.</param>
    /// <param name="id">The widget whose ports changed.</param>
    /// <param name="ports">The new port id by old one.</param>
    /// <param name="to">The widget that has the ports now.</param>
    /// <returns>The end as it is now.</returns>
    public static string Renamed(string end, string id, IReadOnlyDictionary<string, string> ports, string to) =>
        WorkflowEdits.Touches(end, id) && ports.TryGetValue(end[(id.Length + 1)..], out var port) ? $"{to}.{port}" : end;

    /// <summary>
    /// The workflow with every formula that read an output of a step by its old name reading it by its new one:
    /// <c>steps.LLM Chat.response</c> is <c>steps.LLM Chat.answer</c>. Only the output's name changes.
    /// </summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="step">The name formulas read the step by: its label, or its widget's name.</param>
    /// <param name="from">The output's old id.</param>
    /// <param name="to">Its new id.</param>
    /// <returns>The workflow; the same one when no formula read the output.</returns>
    public static WorkflowDocument ReadingAs(WorkflowDocument workflow, string step, string from, string to)
    {
        var reads = new Regex($@"(steps\.{Regex.Escape(step)}\.){Regex.Escape(from)}(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var changed = false;
        var widgets = workflow.Widgets.Select(each =>
        {
            var found = false;
            var properties = each.Properties is null ? null : Copy(each.Properties, ref found);
            changed |= found;
            return found ? each with { Properties = properties!.AsObject() } : each;
        }).ToList();
        return changed ? workflow with { Widgets = widgets } : workflow;

        JsonNode? Copy(JsonNode? node, ref bool found)
        {
            switch (node)
            {
                case JsonObject fields:
                    var copy = new JsonObject();
                    foreach (var field in fields)
                    {
                        copy[field.Key] = Copy(field.Value, ref found);
                    }

                    return copy;
                case JsonArray items:
                    var list = new JsonArray();
                    foreach (var item in items)
                    {
                        list.Add(Copy(item, ref found));
                    }

                    return list;
                case JsonValue value when value.TryGetValue<string>(out var text) && reads.IsMatch(text):
                    found = true;
                    return JsonValue.Create(reads.Replace(text, $"${{1}}{to}"));
                default:
                    return node?.DeepClone();
            }
        }
    }

    /// <summary>The settings of the inputs that keep to a widget, under their new names; <see langword="null"/> when none is left.</summary>
    /// <param name="inputs">The settings by old port id.</param>
    /// <param name="ports">The new port id by old one.</param>
    /// <param name="named">Whether to give the settings of the ports <paramref name="ports"/> names, or those of the others.</param>
    /// <returns>The settings by port id.</returns>
    public static IReadOnlyDictionary<string, InputSettings>? Inputs(IReadOnlyDictionary<string, InputSettings>? inputs, IReadOnlyDictionary<string, string> ports, bool named)
    {
        var kept = (inputs ?? new Dictionary<string, InputSettings>())
            .Where(input => ports.ContainsKey(input.Key) == named)
            .ToDictionary(input => ports.GetValueOrDefault(input.Key, input.Key), input => input.Value, StringComparer.Ordinal);
        return kept.Count == 0 ? null : kept;
    }
}

/// <summary>
/// A widget that let a model answer becomes a Hub (R10.13, DEC-173): what it took as its question is the Hub's Brief,
/// its answer is the Hub's Answer, and an Agent card gives the Hub the agent the widget named. Its links stay.
/// </summary>
public abstract class AnswerToHubMigration : IWidgetMigration
{
    private readonly string _name;
    private readonly IReadOnlyDictionary<string, string> _inputs;
    private readonly IReadOnlyDictionary<string, string> _outputs;

    /// <summary>Creates the migration of one widget.</summary>
    /// <param name="widgetType">The widget's type id.</param>
    /// <param name="fromVersion">The version it upgrades from.</param>
    /// <param name="name">The widget's name, as steps read it.</param>
    /// <param name="inputs">The Hub's input by the widget's.</param>
    /// <param name="output">The widget's output that held the answer.</param>
    protected AnswerToHubMigration(string widgetType, int fromVersion, string name, IReadOnlyDictionary<string, string> inputs, string output)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        (WidgetType, FromVersion, _name, _inputs) = (widgetType, fromVersion, name, inputs);
        _outputs = new Dictionary<string, string>(StringComparer.Ordinal) { [output] = "answer" };
    }

    /// <inheritdoc />
    public string WidgetType { get; }

    /// <inheritdoc />
    public int FromVersion { get; }

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var agent = node.Text(HubUpgrades.AgentProperty);
        var shown = node.Result?.Outputs is { Count: > 0 } outputs
            ? node.Result with { Outputs = outputs.ToDictionary(output => _outputs.GetValueOrDefault(output.Key, output.Key), output => output.Value, StringComparer.Ordinal) }
            : node.Result;
        var hub = workflow.Retyped(node, HubWidget.TypeId, 1, _name) with
        {
            Properties = [],
            Inputs = HubUpgrades.Inputs(node.Inputs, _inputs, named: true),
            Result = shown,
        };
        var links = workflow.Links.Select(link => link with
        {
            From = HubUpgrades.Renamed(link.From, node.Id, _outputs, node.Id),
            To = HubUpgrades.Renamed(link.To, node.Id, _inputs, node.Id),
        });
        var renamed = _outputs.Where(output => output.Key != output.Value)
            .Aggregate(workflow.With(hub) with { Links = [.. links] }, (each, output) => HubUpgrades.ReadingAs(each, hub.Label ?? _name, output.Key, output.Value));
        var (upgraded, card) = HubUpgrades.LinkAgent(renamed, hub, hub.Id, agent);
        return new WidgetMigrationResult(upgraded, card is null
            ? "It is now a Hub, and its answer is the Hub's Answer. It named no agent: link an Agent card to its Agent input."
            : $"It is now a Hub, and its answer is the Hub's Answer. The Agent card \"{card}\" gives it the agent \"{agent}\".");
    }
}

/// <summary>LLM Chat, version 2: a Hub whose Brief is the prompt and whose Answer is the reply.</summary>
public sealed class LlmChatHubMigration() : AnswerToHubMigration(
    TypeId, 2, "LLM Chat", new Dictionary<string, string>(StringComparer.Ordinal) { ["prompt"] = "brief", ["ontology"] = "blueprint" }, "response")
{
    /// <summary>The type id of LLM Chat. No widget has it any more.</summary>
    public const string TypeId = "flowchemy.llm-chat";
}

/// <summary>Ask Agent, version 1: a Hub whose Brief is the question. In a lead's frame the Hub is the helper.</summary>
public sealed class AskAgentHubMigration() : AnswerToHubMigration(
    TypeId, 1, "Ask Agent", new Dictionary<string, string>(StringComparer.Ordinal) { ["question"] = "brief", ["context"] = "context" }, "answer")
{
    /// <summary>The type id of Ask Agent, the Agent widget as it ran between DEC-172 and the Hub. No widget has it any more.</summary>
    public const string TypeId = "flowchemy.ask-agent";
}

/// <summary>
/// Extract, version 2 to 3 (R10.14, DEC-174): Extract is Data, and an output takes its agent from a Hub. A Hub is added
/// before it, with an Agent card that gives the Hub the agent Extract named; its documents, its fields, its corrections
/// and what is linked after it stay as they are.
/// </summary>
public sealed class ExtractDataMigration : IWidgetMigration
{
    private static readonly Dictionary<string, string> Moved = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public string WidgetType => Data.ExtractWidget.TypeId;

    /// <inheritdoc />
    public int FromVersion => 2;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        var (linked, hub, card, agent) = HubUpgrades.HubBefore(workflow, node, Moved);
        return new WidgetMigrationResult(linked, card is null
            ? $"Extract is now Data, and takes its agent from the Hub \"{hub.Id}\" before it. It named no agent: link an Agent card to the Hub."
            : $"Extract is now Data, and takes its agent from the Hub \"{hub.Id}\" before it: the Agent card \"{card}\" gives the Hub the agent \"{agent}\". Its documents, fields and corrections are as they were.");
    }
}

/// <summary>
/// Chat, version 2 to 3 (R10.13, DEC-173): Chat is the Conversation. What was linked to it is linked to a Hub added
/// before it, an Agent card gives the Hub the agent Chat named, and the Hub is linked to the Conversation. A linked
/// Question stays where it was.
/// </summary>
public sealed class ChatConversationMigration : IWidgetMigration
{
    private static readonly Dictionary<string, string> Moved = new(StringComparer.Ordinal)
    {
        ["knowledge"] = "knowledge",
        ["tables"] = "tables",
        ["ontology"] = "blueprint",
        ["brief"] = "brief",
    };

    /// <inheritdoc />
    public string WidgetType => ConversationWidget.TypeId;

    /// <inheritdoc />
    public int FromVersion => 2;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        var (linked, hub, card, agent) = HubUpgrades.HubBefore(workflow, node, Moved);
        return new WidgetMigrationResult(linked, card is null
            ? $"It is now the Conversation: what was linked to it is linked to the Hub \"{hub.Id}\" before it. It named no agent: link an Agent card to the Hub."
            : $"It is now the Conversation: what was linked to it is linked to the Hub \"{hub.Id}\" before it, and the Agent card \"{card}\" gives the Hub the agent \"{agent}\". What is linked after it runs when you press Use this.");
    }
}
