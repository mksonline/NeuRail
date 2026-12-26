using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// The edits widget migrations share (rule of two): change, retype or remove a node with everything that names it, and
/// give a widget the result another one showed.
/// </summary>
internal static class WorkflowEdits
{
    /// <summary>Replaces a node by the one with the same id.</summary>
    public static WorkflowDocument With(this WorkflowDocument workflow, WidgetNode node) =>
        workflow with { Widgets = [.. workflow.Widgets.Select(each => each.Id == node.Id ? node : each)] };

    /// <summary>Removes a node with its links and its place in a frame.</summary>
    public static WorkflowDocument Without(this WorkflowDocument workflow, string id) => workflow with
    {
        Widgets = [.. workflow.Widgets.Where(node => node.Id != id)],
        Links = [.. workflow.Links.Where(link => !Touches(link.From, id) && !Touches(link.To, id))],
        Frames = workflow.Frames is null ? null : [.. workflow.Frames.Select(frame => frame with { Widgets = [.. frame.Widgets.Where(member => member != id)] })],
    };

    /// <summary>
    /// Gives a node another type. A node without a label takes its old name when a formula reads it by that name
    /// (<c>steps.Prompt Template.prompt</c>), so the formula still finds it.
    /// </summary>
    public static WidgetNode Retyped(this WorkflowDocument workflow, WidgetNode node, string type, int version, string oldName)
    {
        var readByName = string.IsNullOrWhiteSpace(node.Label)
            && workflow.Widgets.Any(each => Reads(each.Properties, oldName));
        return node with { Type = type, Version = version, Label = readByName ? oldName : node.Label };
    }

    /// <summary>Shows one of a node's outputs as a result under a name; an output shown already keeps both names.</summary>
    public static WidgetNode Showing(this WidgetNode node, string port, string name)
    {
        var outputs = new Dictionary<string, string>(node.Result?.Outputs ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        var names = new[] { outputs.GetValueOrDefault(port), name }.Where(each => !string.IsNullOrWhiteSpace(each)).Distinct(StringComparer.Ordinal);
        var joined = string.Join(", ", names);
        outputs[port] = joined.Length <= ResultSettings.MaxNameLength ? joined : joined[..ResultSettings.MaxNameLength];
        return node with { Result = (node.Result ?? new ResultSettings()) with { Show = null, Outputs = outputs } };
    }

    /// <summary>Whether a frame holds the widget as a step.</summary>
    /// <summary>An id no widget of the workflow has: the wanted one, cut to 60 characters, else with a number after it.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="wanted">The id wanted for a widget a migration adds.</param>
    /// <returns>The free id.</returns>
    public static string FreeId(WorkflowDocument workflow, string wanted)
    {
        var stem = wanted.Length > 60 ? wanted[..60] : wanted;
        var candidate = stem;
        for (var number = 2; workflow.Widgets.Any(node => node.Id == candidate); number++)
        {
            candidate = $"{stem}-{number}";
        }

        return candidate;
    }

    public static bool HoldsInFrame(this WorkflowDocument workflow, string id) => workflow.Frames?.Any(frame => frame.Widgets.Contains(id)) == true;

    /// <summary>A text property, trimmed; empty when it isn't set or isn't text.</summary>
    public static string Text(this WidgetNode node, string property) =>
        node.Properties?[property] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    /// <summary>What to call a node in a message: its label, else its id.</summary>
    public static string NameOf(WidgetNode node) => string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label;

    /// <summary>Whether a link's end is a port of the widget.</summary>
    public static bool Touches(string end, string id) => end.StartsWith(id + ".", StringComparison.Ordinal);

    // Every old node of a workflow asks this of every other one, so each node's properties are gone through once per name.
    private static readonly ConditionalWeakTable<JsonObject, ConcurrentDictionary<string, bool>> ReadNames = [];

    private static bool Reads(JsonObject? properties, string name) => properties is not null
        && ReadNames.GetOrCreateValue(properties).GetOrAdd(name, _ => properties.Any(property => property.Value?.ToJsonString() is { } text
            && text.Contains("steps", StringComparison.OrdinalIgnoreCase) && text.Contains(name, StringComparison.OrdinalIgnoreCase)));
}
