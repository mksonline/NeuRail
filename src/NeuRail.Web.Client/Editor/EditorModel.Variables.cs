using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;

namespace NeuRail.Web.Client.Editor;

// The rows of Variables (R9.9) and the outputs that follow them (R9.10).
public sealed partial class EditorModel
{
    // Rows that lost their output to a name that can't have one, such as "Hire year", with the output they had: their links
    // still leave from it, and follow once the row has a good name again.
    private readonly Dictionary<string, List<(int Index, string Name, string Port)>> _heldPorts = new(StringComparer.Ordinal);

    /// <summary>
    /// Sets the rows of a widget that keeps variables. A row that was there before keeps its links and the name its result
    /// is shown under when its variable is renamed, also through a name that can't have an output.
    /// </summary>
    /// <param name="id">The widget.</param>
    /// <param name="rows">The rows, each with its place before the change, or <see langword="null"/> for a new one.</param>
    public void SetVariableRows(string id, IReadOnlyList<(int? Was, VariableRow Row)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (Find(id) is not { Descriptor: { VariablesProperty: { } property } descriptor } node)
        {
            return;
        }

        // Of two rows with one name, the first has the output.
        var before = descriptor.VariableRows(node.Properties).Select(each => (each.Index, Port: PortOf(node, each.Row.Name)))
            .DistinctBy(each => each.Port ?? each.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToDictionary(each => each.Index, each => each.Port);
        foreach (var (index, name, port) in _heldPorts.GetValueOrDefault(id) ?? [])
        {
            // Unless another variable has taken that output since, and its links with it.
            if (before.TryGetValue(index, out var has) && has is null && descriptor.VariableRows(node.Properties).Any(each => each.Index == index && each.Row.Name == name)
                && node.Outputs.All(output => output.Id != port))
            {
                before[index] = port;
            }
        }

        if (!Write(id, property, rows.Count == 0 ? null : new JsonArray([.. rows.Select(each => (JsonNode)each.Row.ToJson())])))
        {
            return;
        }

        _heldPorts[id] = [.. rows.Select((each, index) => (Index: index, each.Row.Name, Port: each.Was is { } was && PortOf(node, each.Row.Name) is null ? before.GetValueOrDefault(was) : null))
            .Where(each => each.Port is not null).Select(each => (each.Index, each.Name, each.Port!))];
        var moved = rows.Where(each => each.Was is not null)
            .Select(each => (From: before.GetValueOrDefault(each.Was!.Value), To: PortOf(node, each.Row.Name)))
            .Where(each => each.From is not null && each.To is not null && each.From != each.To)
            .ToDictionary(each => each.From!, each => each.To!, StringComparer.Ordinal);
        if (moved.Count > 0)
        {
            for (var i = 0; i < _links.Count; i++)
            {
                if (_links[i].From.WidgetId == id && moved.TryGetValue(_links[i].From.PortId, out var port))
                {
                    _links[i] = _links[i] with { From = new PortAddress(id, port) };
                }
            }

            if (node.Result?.Outputs is { } shown)
            {
                node.Result = node.Result with { Outputs = shown.ToDictionary(pair => moved.GetValueOrDefault(pair.Key, pair.Key), pair => pair.Value, StringComparer.Ordinal) };
            }
        }

        ForgetFixes(id, property);
        Touch(node);
    }

    /// <summary>
    /// The outputs links still leave a widget from although it doesn't have them any more, as after a variable was removed.
    /// The card keeps showing them, so the link can be seen and removed.
    /// </summary>
    /// <param name="node">The widget.</param>
    /// <returns>The port ids; none for a widget whose type isn't known.</returns>
    public IReadOnlyList<string> LostOutputsOf(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.Descriptor is not { VariableOutputs: true }
            ? []
            : [.. _links.Where(link => link.From.WidgetId == node.Id).Select(link => link.From.PortId).Distinct(StringComparer.Ordinal).Where(port => node.Outputs.All(output => output.Id != port))];
    }

    /// <summary>What a row takes the place of, for this workflow (R9.9).</summary>
    /// <param name="row">The row.</param>
    /// <returns>Such as "Replaces the project's Region in this workflow.", or <see langword="null"/>.</returns>
    public string? ReplacedBy(VariableRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var place = row.From is VariableSource.Here or VariableSource.Run && Names.Project.Contains(row.Name) ? "project"
            : row.From != VariableSource.Workspace && Names.Variables.Contains(row.Name) ? "workspace"
            : null;
        return place is null ? null : $"Replaces the {place}'s {row.Name} in this workflow.";
    }

    // The output that carries a variable; none for the second of two names that give the same id.
    private static string? PortOf(EditorNode node, string name) =>
        node.Descriptor?.OutputIdOf(name) is { } port && node.Outputs.Any(output => output.Id == port && output.Label == name) ? port : null;

    private IEnumerable<ValidationIssue> VariableIssues(EditorNode node)
    {
        if (node.Descriptor is not { VariablesProperty: { } property } descriptor || descriptor.VariableRows(node.Properties) is not { Count: > 0 } rows)
        {
            return [];
        }

        var issues = VariableRules.Check(rows, descriptor);
        if (Names.Loaded)
        {
            issues = issues.Concat(rows
                .Where(each => (each.Row.From == VariableSource.Project && !Names.Project.Contains(each.Row.Name))
                    || (each.Row.From == VariableSource.Workspace && !Names.Variables.Contains(each.Row.Name)))
                .Select(each => ReferenceRules.MissingShared(each.Row)));
            issues = issues.Concat(rows
                .Where(each => each.Row.From is VariableSource.Here or VariableSource.Run && each.Row.Value is { } value && ReferenceSyntax.Variable.HasReferences(value))
                .SelectMany(each => MissingNames(each.Row.Value!)));
        }

        return issues.Select(issue => issue.On(node.Id, property));
    }
}
