using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Prompts;

/// <summary>Prompt Template becomes a version 1 Brief with the same text and values (R9.6), which <see cref="BriefVariablesMigration"/> then upgrades.</summary>
public sealed class PromptTemplateMigration : IWidgetMigration
{
    /// <inheritdoc />
    public string WidgetType => "flowchemy.prompt-template";

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var template = properties["template"]?.DeepClone();
        properties.Remove("template");
        if (template is not null)
        {
            // An old node can hold a property its type never had.
            properties.Remove("brief");
            properties.Insert(0, "brief", template);
        }

        return new WidgetMigrationResult(
            workflow.With(workflow.Retyped(node, BriefWidget.TypeId, 1, "Prompt Template") with { Properties = properties }),
            "Prompt Template is now Brief, with the same text.");
    }
}

/// <summary>
/// Upgrades a version 1 Brief, which kept values for its placeholders in a Variables setting, to version 2, whose text
/// has them (R9.6): each value is written where its placeholder was, unless a linked input of that name fills it, as it
/// did before.
/// </summary>
public sealed class BriefVariablesMigration : IWidgetMigration
{
    /// <inheritdoc />
    public string WidgetType => BriefWidget.TypeId;

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var variables = properties["variables"] as JsonObject;
        properties.Remove("variables");
        var text = node.Text("brief") is { Length: > 0 } ? properties["brief"]!.GetValue<string>() : string.Empty;
        var links = workflow.Links.Where(link => link.To == $"{node.Id}.input").Select(link => link.Name ?? BriefWidget.InputPlaceholder).ToHashSet(StringComparer.Ordinal);
        var inFrame = workflow.HoldsInFrame(node.Id);
        var used = TemplateText.Placeholders(text).ToHashSet(StringComparer.Ordinal);
        var values = (variables ?? [])
            .Where(pair => used.Contains(pair.Key) && !links.Contains(pair.Key) && pair.Value?.GetValueKind() == JsonValueKind.String)
            .ToDictionary(pair => pair.Key, pair => TemplateText.Escape(pair.Value!.GetValue<string>(), inFrame), StringComparer.Ordinal);
        if (values.Count > 0)
        {
            properties["brief"] = TemplateText.Write(text, values);
        }

        return new WidgetMigrationResult(
            workflow.With(node with { Properties = properties }),
            values.Count > 0
                ? $"The values of {string.Join(", ", values.Keys.Select(name => $"{{{name}}}"))} are now written in its text; its Variables setting is gone."
                : "It can say who it is for, its tone, length and format; its Variables setting is gone.");
    }
}
