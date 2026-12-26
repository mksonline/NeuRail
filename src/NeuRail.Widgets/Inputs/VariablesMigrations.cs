using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NeuRail.Core.Expressions;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Variables;
using NeuRail.Widgets.Logic;
using NeuRail.Widgets.Prompts;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Inputs;

/// <summary>Start becomes Variables (R9.12): each of its lines is a row that is asked before a run, with the same type and default.</summary>
public sealed class StartMigration : IWidgetMigration
{
    /// <inheritdoc />
    public string WidgetType => VariablesWidget.TypeId;

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var properties = node.Properties?.DeepClone().AsObject() ?? [];
        var unread = new List<string>();
        var rows = new JsonArray();
        foreach (var (name, line) in properties["inputs"] as JsonObject ?? [])
        {
            var spec = line?.GetValueKind() == JsonValueKind.String ? line.GetValue<string>() : null;
            if (!RunInput.TryParse(name, spec, out var input, out _))
            {
                unread.Add(name);
                input = new RunInput(name.Trim(), VariableType.Text, false, null);
            }

            rows.Add(new VariableRow(input!.Name) { From = VariableSource.Run, Type = input.Type, Required = input.Required, Value = input.Default }.ToJson());
        }

        properties.Remove("inputs");
        if (rows.Count > 0)
        {
            properties[VariableRows.Property] = rows;
        }

        return new WidgetMigrationResult(
            workflow.With(workflow.Retyped(node, VariablesWidget.TypeId, 2, "Start") with { Properties = properties }),
            "Start is now Variables; a run asks for the same values."
                + (unread.Count > 0 ? $" It couldn't read the line for {string.Join(", ", unread)}, so check that row." : string.Empty));
    }
}

/// <summary>
/// Text Input becomes a row of Variables (R9.12): all of a workflow go into one widget, named from their labels, with
/// their links kept. One whose text only makes sense where it stands, inside a frame's item or after a Set Variable, becomes a
/// Brief instead.
/// </summary>
public sealed partial class TextInputMigration : IWidgetMigration
{
    private static readonly string[] LoopValues = ["{{item}}", "{{index}}", "{{round}}"];

    /// <inheritdoc />
    public string WidgetType => "flowchemy.text-input";

    /// <inheritdoc />
    public int FromVersion => 1;

    /// <inheritdoc />
    public bool AfterOthers => true;

    /// <inheritdoc />
    public WidgetMigrationResult Migrate(WorkflowDocument workflow, WidgetNode node)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(node);
        var text = node.Properties?["value"] is JsonValue value && value.TryGetValue<string>(out var typed) ? typed : string.Empty;

        // The last one, so a text that reads a run input still finds it set.
        var target = workflow.Widgets.LastOrDefault(each => each.Type == VariablesWidget.TypeId && !InFrame(workflow, each.Id));
        var rows = VariableRow.ReadAll(target?.Properties?[VariableRows.Property]);
        if (StaysInPlace(workflow, node, text) || rows.Count >= VariableRow.MaxRows)
        {
            return AsBrief(workflow, node, text);
        }

        var name = NameFor(workflow, node, rows);
        var row = new VariableRow(name) { Type = text.Length > VariableTypes.MaxLength || text.Contains('\n', StringComparison.Ordinal) ? VariableType.LongText : VariableType.Text, Value = text };
        var port = VariablesWidget.OutputIdOf(name)!;
        var host = target ?? node with { Type = VariablesWidget.TypeId, Version = 2, Label = null, Properties = [], Result = null };
        var properties = host.Properties?.DeepClone().AsObject() ?? [];
        properties[VariableRows.Property] = new JsonArray([.. rows.Append(row).Select(each => (JsonNode)each.ToJson())]);
        host = host with { Properties = properties };
        if (ShownAs(node) is { } shown)
        {
            host = host.Showing(port, shown);
        }

        var moved = workflow with
        {
            Links = [.. workflow.Links.Select(link => link.From == $"{node.Id}.text" ? link with { From = $"{host.Id}.{port}" } : link)],
        };
        moved = Rewritten(target is null ? OutOfFrames(moved, node.Id) : moved.Without(node.Id), node, _ => $"$var:{name}").With(host);
        return new WidgetMigrationResult(moved, target is null
            ? $"Text Input is now Variables: its text is the variable {name}, linked as before."
            : $"Its text is now the variable {name} in \"{NameOf(host)}\", linked as before.")
        {
            TakenOverBy = target?.Id,
        };
    }

    // A text with a frame's item in it, one that goes back to the frame's owner, and one that reads what a step sets first.
    private static bool StaysInPlace(WorkflowDocument workflow, WidgetNode node, string text)
    {
        if (text.Length > VariableTypes.MaxLongLength)
        {
            return true;
        }

        if (workflow.Frames?.FirstOrDefault(frame => frame.Widgets.Contains(node.Id)) is { } frame
            && (LoopValues.Any(fill => text.Contains(fill, StringComparison.Ordinal))
                || workflow.Links.Any(link => link.From == $"{node.Id}.text" && WorkflowEdits.Touches(link.To, frame.Owner))))
        {
            return true;
        }

        var set = SetByWidgets(workflow);
        return ReferenceSyntax.Variable.HasReferences(text) && ReferenceSyntax.Variable.ReferencedNames(text).Any(set.Contains);
    }

    private static WidgetMigrationResult AsBrief(WorkflowDocument workflow, WidgetNode node, string text)
    {
        var brief = node with
        {
            Type = BriefWidget.TypeId,
            Version = 2,
            Properties = new JsonObject { ["brief"] = TemplateText.Escape(text, InFrame(workflow, node.Id)) },
            Result = ShownAs(node) is { } shown ? (node with { Result = null }).Showing("prompt", shown).Result : node.Result,
        };
        var kept = workflow with
        {
            Links = [.. workflow.Links.Select(link => link.From == $"{node.Id}.text" ? link with { From = $"{node.Id}.prompt" } : link)],
        };
        return new WidgetMigrationResult(
            Rewritten(kept, node, step => $"steps.{step}.prompt").With(brief), "Text Input is now Brief here, because its text belongs to this place in the flow.");
    }

    // The name the text was shown under as a result; null when it wasn't shown.
    private static string? ShownAs(WidgetNode node) => node.Result switch
    {
        null or { Show: false } => null,
        { Outputs: { } outputs } when outputs.TryGetValue("text", out var name) => name,
        { Show: true } result => result.Name ?? node.Label ?? string.Empty,
        _ => null,
    };

    // The label in PascalCase. A name the workflow reads or sets already is another variable, so this one gets a longer name.
    private static string NameFor(WorkflowDocument workflow, WidgetNode node, IReadOnlyList<VariableRow> rows)
    {
        var words = Words().Matches(node.Label ?? string.Empty).Select(match => char.ToUpperInvariant(match.Value[0]) + match.Value[1..]);
        var stem = string.Concat(words);
        stem = stem.Length == 0 ? "Text" : char.IsAsciiLetter(stem[0]) ? stem : "Text" + stem;
        stem = stem.Length > 56 ? stem[..56] : stem;

        var taken = SetByWidgets(workflow);
        taken.UnionWith(rows.Select(row => row.Name));
        foreach (var text in workflow.Widgets.SelectMany(TextsOf).Where(ReferenceSyntax.Variable.HasReferences))
        {
            taken.UnionWith(ReferenceSyntax.Variable.ReferencedNames(text));
        }

        var ports = rows.Select(row => VariablesWidget.OutputIdOf(row.Name)).ToHashSet(StringComparer.Ordinal);
        if (taken.Contains(stem) && !stem.EndsWith("Text", StringComparison.Ordinal))
        {
            stem += "Text";
        }

        var name = stem;
        for (var i = 2; taken.Contains(name) || ports.Contains(VariablesWidget.OutputIdOf(name)); i++)
        {
            name = $"{stem}{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }

        return name;
    }

    private static HashSet<string> SetByWidgets(WorkflowDocument workflow) => workflow.Widgets
        .Where(each => each.Type == SetVariableWidget.TypeId)
        .Select(each => each.Text("name"))
        .Where(name => name.Length > 0)
        .ToHashSet(ReferenceNames.Comparer);

    private static bool InFrame(WorkflowDocument workflow, string id) => workflow.Frames?.Any(frame => frame.Widgets.Contains(id)) == true;

    private static WorkflowDocument OutOfFrames(WorkflowDocument workflow, string id) => workflow with
    {
        Frames = workflow.Frames is null ? null : [.. workflow.Frames.Select(frame => frame with { Widgets = [.. frame.Widgets.Where(member => member != id)] })],
    };

    private static string NameOf(WidgetNode node) => string.IsNullOrWhiteSpace(node.Label) ? "Variables" : node.Label;

    private static IEnumerable<string> TextsOf(WidgetNode node) =>
        (node.Properties ?? []).SelectMany(pair => TextsIn(pair.Value)).Concat(node.Result?.Outputs?.Values ?? []).Append(node.Result?.Name ?? string.Empty);

    private static IEnumerable<string> TextsIn(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => [text],
        JsonObject fields => fields.SelectMany(field => TextsIn(field.Value)),
        JsonArray items => items.SelectMany(TextsIn),
        _ => [],
    };

    // Formulas read the text as steps.<label or id>.text. Only what reads as a formula with that step is changed, not prose.
    private static WorkflowDocument Rewritten(WorkflowDocument workflow, WidgetNode node, Func<string, string> with)
    {
        var steps = new[] { node.Id, node.Label?.Trim() }.OfType<string>().Where(step => step.Length > 0)
            .Where(step => !workflow.Widgets.Any(other => other.Id != node.Id && string.Equals(other.Id, step, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return workflow with { Widgets = [.. workflow.Widgets.Select(Changed)] };

        WidgetNode Changed(WidgetNode each)
        {
            JsonObject? properties = null;
            foreach (var (id, property) in each.Properties ?? [])
            {
                if (property is not JsonValue value || !value.TryGetValue<string>(out var text) || !text.Contains("steps.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var read = Expression.Analyze(text);
                var formula = text;
                foreach (var step in read.Problems.Count > 0 ? [] : steps.Where(step => read.Steps.Contains(step, StringComparer.OrdinalIgnoreCase)))
                {
                    formula = Regex.Replace(
                        formula, $@"\bsteps\.({Regex.Escape(step)})\.text\b", match => with(match.Groups[1].Value), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                }

                if (formula != text)
                {
                    properties ??= each.Properties!.DeepClone().AsObject();
                    properties[id] = formula;
                }
            }

            return properties is null ? each : each with { Properties = properties };
        }
    }

    [GeneratedRegex("[A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}

/// <summary>Where Variables keeps its rows, for the migrations.</summary>
internal static class VariableRows
{
    /// <summary>The property's id.</summary>
    public const string Property = "rows";
}
