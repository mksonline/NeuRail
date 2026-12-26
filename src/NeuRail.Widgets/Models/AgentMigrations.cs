using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Data;
using NeuRail.Widgets.Flow;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Models;

/// <summary>
/// Turns a widget's own model settings into an agent of the project (R10.8, DEC-172): its assistant or its connection
/// and model, its role, system prompt, temperature and reply length become the agent the widget then names. A widget
/// that named a saved assistant gets what that assistant held as its setup, so it answers as before. An agent the
/// project has already for the same work is named again instead of made twice.
/// </summary>
public abstract class ModelSettingsMigration : IWidgetMigration
{
    private static readonly string[] Settings = ["assistant", "credential", "model", "role", "roleDials", "systemPrompt", "temperature", "maxOutputTokens"];
    private static readonly string[] LoopSettings = ["tools", "maxSteps", "maxTokens", "askBefore", "purpose"];
    private readonly string _widgetName;
    private readonly bool _loop;

    /// <summary>What a node is told when its project holds as many agents as it may and none does its work.</summary>
    internal const string FullProject = "It now names an agent of the project, but the project holds as many agents as it may: pick one of them as its agent.";

    /// <summary>Says what of a node's settings the agent couldn't hold (<see cref="AgentDefinition.Fitted"/>), for the note of an upgrade.</summary>
    /// <param name="wanted">The agent the settings describe.</param>
    /// <param name="fitted">It within the rules.</param>
    /// <returns>A sentence to add, with a space before it, or nothing.</returns>
    internal static string LeftOut(AgentDefinition wanted, AgentDefinition fitted) =>
        ReferenceEquals(wanted, fitted) ? string.Empty
        : wanted.Instructions is not null && fitted.Instructions is null ? " Its prompt looked as if it held a secret and was left out: a project's file holds its agents, so keep a secret under Credentials."
        : " Some of its settings were outside what an agent may hold and were brought into range: open the agent and check it.";

    /// <summary>Creates the migration of one widget type.</summary>
    /// <param name="widgetType">The widget's type id.</param>
    /// <param name="fromVersion">The version that held the settings.</param>
    /// <param name="widgetName">The widget's name, for an agent of a node that has no label.</param>
    /// <param name="loop">Whether the widget also held tools, steps, tokens, when to ask and what it is for.</param>
    protected ModelSettingsMigration(string widgetType, int fromVersion, string widgetName, bool loop = false)
    {
        WidgetType = widgetType;
        FromVersion = fromVersion;
        _widgetName = widgetName;
        _loop = loop;
    }

    /// <inheritdoc />
    public string WidgetType { get; }

    /// <inheritdoc />
    public int FromVersion { get; }

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) => Migrate(workflow, node, new MigrationContext());

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node, MigrationContext context)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var wanted = Read(properties, node, context);
        foreach (var setting in _loop ? Settings.Concat(LoopSettings) : Settings)
        {
            properties.Remove(setting);
        }

        // An old node can hold a property its type never had.
        properties.Remove("agent");
        var after = Retyped(workflow, node);
        if (wanted is null)
        {
            return new WidgetMigrationResult(workflow.With(after with { Properties = properties }), "It now names an agent of the project. It named no assistant, so pick or make its agent.");
        }

        // Last, so that a node that can't be upgraded leaves no agent behind.
        var fitted = wanted.Fitted();
        if (context.Adopt(fitted) is not { } agent)
        {
            return new WidgetMigrationResult(workflow.With(after with { Properties = properties }), FullProject);
        }

        properties.Insert(0, "agent", agent.Name);
        return new WidgetMigrationResult(
            workflow.With(after with { Properties = properties }),
            $"Its assistant, model and role are now the agent \"{agent.Name}\" of the project, which other workflows of the project can pick too.{LeftOut(wanted, fitted)}");
    }

    /// <summary>The node as it goes on: itself, or under another type.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="node">The node.</param>
    /// <returns>The node, before its properties change.</returns>
    protected virtual WidgetNode Retyped(WorkflowDocument workflow, WidgetNode node) => node;

    // The agent the node's settings describe, or null when it named neither an assistant nor a connection and a model.
    private AgentDefinition? Read(JsonObject properties, WidgetNode node, MigrationContext context)
    {
        var own = string.IsNullOrWhiteSpace(node.Label) ? _widgetName : node.Label;
        var role = Text(properties, "role");
        var dials = Dials(properties["roleDials"]);
        var prompt = Text(properties, "systemPrompt", trim: false);
        AgentDefinition agent;
        if (Text(properties, "assistant") is { } assistant)
        {
            // As the widget ran: the assistant's setup, with the widget's role in place of the assistant's and its prompt after.
            var saved = context.SavedSetup(assistant);
            agent = new AgentDefinition
            {
                Name = role is null && prompt is null && !HoldsLoop(properties) ? assistant : own,
                Assistant = assistant,
                Model = saved?.Model,
                Role = role ?? saved?.Role,
                RoleDials = role is null ? saved?.RoleDials : dials,
                Instructions = string.Join("\n\n", new[] { saved?.Instructions, prompt }.Where(text => !string.IsNullOrWhiteSpace(text))) is { Length: > 0 } both ? both : null,
                Temperature = saved?.Temperature,
                MaxOutputTokens = saved?.MaxOutputTokens,
            };
        }
        else if (Text(properties, "credential") is null && Text(properties, "model") is null)
        {
            return null;
        }
        else
        {
            agent = new AgentDefinition
            {
                Name = own,
                Assistant = Text(properties, "credential"),
                Model = Text(properties, "model"),
                Role = role,
                RoleDials = role is null ? null : dials,
                Instructions = prompt,
                Temperature = Number(properties["temperature"]) ?? 0.7,
                MaxOutputTokens = (int?)Number(properties["maxOutputTokens"]),
            };
        }

        return !_loop ? agent : agent with
        {
            Purpose = Text(properties, "purpose") is { } purpose ? OneLine(purpose) : null,
            Tools = properties["tools"] is JsonArray tools && Names(tools) is { Count: > 0 } names ? names : null,
            MaxSteps = (int?)Number(properties["maxSteps"]) is { } steps && steps != AgentDefinition.DefaultSteps ? steps : null,
            MaxTokens = (int?)Number(properties["maxTokens"]) is { } tokens && tokens != AgentDefinition.DefaultTokens ? tokens : null,
            AskBeforeEveryCall = string.Equals(Text(properties, "askBefore"), "everyCall", StringComparison.OrdinalIgnoreCase),
        };
    }

    private static bool HoldsLoop(JsonObject properties) => LoopSettings.Any(setting => properties[setting] is JsonArray { Count: > 0 } or JsonValue);

    private static string? Text(JsonObject properties, string id, bool trim = true) =>
        properties[id] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() is var text && !string.IsNullOrWhiteSpace(text)
            ? trim ? text.Trim() : text
            : null;

    // By its text: a number of a document built in memory holds an int or a double, and neither reads as the other.
    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            && double.TryParse(value.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number
            : null;

    private static Dictionary<string, string>? Dials(JsonNode? node) => node is JsonObject { Count: > 0 } dials
        ? dials.Where(dial => dial.Value is JsonValue).ToDictionary(dial => dial.Key, dial => dial.Value!.ToString(), StringComparer.Ordinal)
        : null;

    private static List<string> Names(JsonArray tools) =>
        [.. tools.Where(tool => tool?.GetValueKind() == JsonValueKind.String).Select(tool => tool!.GetValue<string>().Trim()).Where(tool => tool.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string OneLine(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= AgentDefinition.MaxPurposeLength ? line : line[..AgentDefinition.MaxPurposeLength];
    }
}

/// <summary>LLM Chat, version 1 to 2: its model settings become an agent of the project.</summary>
public sealed class LlmChatAgentMigration() : ModelSettingsMigration(LlmChatHubMigration.TypeId, 1, "LLM Chat");

/// <summary>Chat, version 1 to 2: its model settings become an agent of the project.</summary>
public sealed class ChatAgentMigration() : ModelSettingsMigration(ConversationWidget.TypeId, 1, "Chat");

/// <summary>Extract, version 1 to 2: its model settings become an agent of the project.</summary>
public sealed class ExtractAgentMigration() : ModelSettingsMigration(ExtractWidget.TypeId, 1, "Extract");

/// <summary>Lead Agent, version 1 to 2: its model settings become an agent of the project; its budget for the frame stays.</summary>
public sealed class LeadAgentAgentMigration() : ModelSettingsMigration(LeadAgentWidget.TypeId, 1, "Lead Agent");

/// <summary>
/// Agent, version 1: the widget that ran is Ask Agent, which the next upgrade makes a Hub (DEC-173), and its model settings, tools, budget and purpose are an agent
/// of the project. Agent, version 2, is the card that gives an agent and runs nothing.
/// </summary>
public sealed class AgentRunMigration() : ModelSettingsMigration(AgentWidget.TypeId, 1, "Agent", loop: true)
{
    /// <inheritdoc />
    protected override WidgetNode Retyped(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return workflow.Retyped(node, AskAgentHubMigration.TypeId, 1, "Agent");
    }
}

/// <summary>
/// A widget that named an assistant for one helper call now names an agent (R10.8): the property that held the
/// assistant's name holds the name of an agent with that assistant and what the assistant held as its setup.
/// </summary>
public abstract class AssistantToAgentMigration : IWidgetMigration
{
    private readonly string _from;
    private readonly string _to;

    /// <summary>Creates the migration of one widget type.</summary>
    /// <param name="widgetType">The widget's type id.</param>
    /// <param name="fromVersion">The version that named an assistant.</param>
    /// <param name="from">The property that named it.</param>
    /// <param name="to">The property that names the agent.</param>
    protected AssistantToAgentMigration(string widgetType, int fromVersion, string from, string to)
    {
        WidgetType = widgetType;
        FromVersion = fromVersion;
        _from = from;
        _to = to;
    }

    /// <inheritdoc />
    public string WidgetType { get; }

    /// <inheritdoc />
    public int FromVersion { get; }

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node) => Migrate(workflow, node, new MigrationContext());

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node, MigrationContext context)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var assistant = node.Text(_from);
        properties.Remove(_from);
        properties.Remove(_to);
        if (assistant.Length == 0)
        {
            return new WidgetMigrationResult(workflow.With(node with { Properties = properties }), "Where it named an assistant it now names an agent of the project; it named none.");
        }

        var wanted = context.SavedSetup(assistant) ?? new AgentDefinition { Name = assistant, Assistant = assistant };
        var fitted = wanted.Fitted();
        if (context.Adopt(fitted) is not { } agent)
        {
            return new WidgetMigrationResult(workflow.With(node with { Properties = properties }), ModelSettingsMigration.FullProject);
        }

        properties[_to] = agent.Name;
        return new WidgetMigrationResult(
            workflow.With(node with { Properties = properties }),
            $"Where it named the assistant \"{assistant}\" it now names the agent \"{agent.Name}\" of the project, with that assistant.{ModelSettingsMigration.LeftOut(wanted, fitted)}");
    }
}

/// <summary>Repeat Until, version 1 to 2: its judge is an agent.</summary>
public sealed class RepeatJudgeAgentMigration() : AssistantToAgentMigration(RepeatUntilWidget.TypeId, 1, "judge", "judge");

/// <summary>Presentation, version 2 to 3: the assistant that writes speaker notes is an agent.</summary>
public sealed class PresentationAgentMigration() : AssistantToAgentMigration(PresentationWidget.TypeId, 2, "assistant", "agent");

/// <summary>Audio Narration, version 2 to 3: the assistant that rewrites the script is an agent.</summary>
public sealed class AudioNarrationAgentMigration() : AssistantToAgentMigration(AudioNarrationWidget.TypeId, 2, "assistant", "agent");
