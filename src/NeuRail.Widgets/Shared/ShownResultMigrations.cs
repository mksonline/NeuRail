using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Prompts;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Removes a widget whose only job was to show another one's result (R9.5, DEC-160): the widget that fed it now shows
/// that output itself, under the same name. A widget nothing was linked to just goes.
/// </summary>
public abstract class ShownResultMigration : IWidgetMigration
{
    /// <inheritdoc />
    public abstract string WidgetType { get; }

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public bool AfterOthers => true;

    /// <summary>The input that took what to show.</summary>
    protected abstract string InputPort { get; }

    /// <summary>The property that held the result's name.</summary>
    protected abstract string NameProperty { get; }

    /// <summary>The name of a widget that never set one.</summary>
    protected virtual string DefaultName => string.Empty;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var link = workflow.Links.FirstOrDefault(each => each.To == $"{node.Id}.{InputPort}");
        if (link is null || !PortAddress.TryParse(link.From, out var from) || workflow.Widgets.FirstOrDefault(each => each.Id == from.WidgetId) is not { } source)
        {
            return new WidgetMigrationResult(workflow.Without(node.Id), "Nothing was linked to it. A widget shows its own result now.");
        }

        var name = node.Text(NameProperty) is { Length: > 0 } set ? set : node.Label?.Trim() is { Length: > 0 } label ? label : DefaultName;
        if (workflow.Frames?.Any(frame => frame.Owner == source.Id && frame.Widgets.Contains(node.Id)) == true)
        {
            // It showed each item of a frame as it came. Its source is the frame's owner, which has the item only while the
            // frame runs, so a Brief that passes the item on shows it in its place.
            var brief = node with
            {
                Type = BriefWidget.TypeId,
                Version = 2,
                Properties = new JsonObject { ["brief"] = "{input}" },
                Result = new ResultSettings { Show = true, Name = name.Length > 0 ? name : null },
            };
            var kept = workflow.With(brief) with
            {
                Links = [.. workflow.Links.Select(each => each == link ? each with { To = $"{node.Id}.input" } : each)],
            };
            return new WidgetMigrationResult(kept, "It showed each item of its frame; a Brief that passes the item on does that now.");
        }

        var shown = name.Length > 0 ? $" as \"{name}\"" : string.Empty;
        return new WidgetMigrationResult(
            workflow.Without(node.Id).With(source.Showing(from.PortId, name)),
            $"\"{WorkflowEdits.NameOf(source)}\" shows its own result{shown}.")
        {
            TakenOverBy = source.Id,
        };
    }
}

/// <summary>Text Output goes: the widget that fed it shows its own result under the same title (R9.5).</summary>
public sealed class TextOutputMigration : ShownResultMigration
{
    /// <inheritdoc />
    public override string WidgetType => "flowchemy.text-output";

    /// <inheritdoc />
    protected override string InputPort => "text";

    /// <inheritdoc />
    protected override string NameProperty => "title";
}

/// <summary>End goes: the widget that fed it shows its own result under the same name (R9.5).</summary>
public sealed class EndMigration : ShownResultMigration
{
    /// <inheritdoc />
    public override string WidgetType => "flowchemy.end";

    /// <inheritdoc />
    protected override string InputPort => "result";

    /// <inheritdoc />
    protected override string NameProperty => "name";

    /// <inheritdoc />
    protected override string DefaultName => "Result";
}
