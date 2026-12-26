using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The browser's own checks behind a card's badge (R1.27): what a widget still needs before it can run, found at once,
/// without the server. The rules are Core's, the ones the server runs (R7.13, DEC-146): <see cref="PropertyRules"/>, <see cref="WidgetRules"/>,
/// <see cref="ReferenceRules"/>, <see cref="LinkRules"/> and <see cref="WorkflowLoops"/>, so both say the same thing.
/// </summary>
public sealed partial class EditorModel
{
    private HashSet<string>? _setNames;
    private int _setNamesAt = -1;

    /// <summary>
    /// Gets or sets the names of the workspace's variables, API keys and document stores, so references to missing
    /// ones are flagged; <see cref="WorkspaceNames.Empty"/> until the page loads them.
    /// </summary>
    public WorkspaceNames Names { get; set; } = WorkspaceNames.Empty;

    /// <summary>Gets or sets the project's default assistant, which a new widget with an assistant field starts with (R1.24).</summary>
    public string? DefaultAssistant { get; set; }

    /// <summary>Lists a widget's problems, as its badge's tooltip shows them.</summary>
    /// <param name="node">The widget.</param>
    /// <returns>The issues, each with what to do; a property's issue has the property's id as its path. Empty when there are none.</returns>
    public IReadOnlyList<ValidationIssue> IssuesOf(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Descriptor is not { } descriptor)
        {
            return [UnknownWidget.Issue(node.Type, _catalog.Keys).On(node.Id)];
        }

        var issues = new List<ValidationIssue>();
        if (node.Version > descriptor.Version)
        {
            issues.Add(NewerVersion.Issue(node.Id, node.Version, descriptor).On(node.Id));
        }

        var links = _links.Where(link => link.To.WidgetId == node.Id).ToLookup(link => link.To.PortId, StringComparer.Ordinal);
        issues.AddRange(LinkRules.Unlinked(node.Id, descriptor, links.Contains));
        issues.AddRange(LinkIssues(descriptor, links));
        foreach (var property in descriptor.Properties)
        {
            issues.AddRange(IssuesOf(property, node.ValueOf(property)).Select(issue => issue.On(node.Id, property.Id)));
        }

        issues.AddRange(WidgetRules.Check(descriptor.Properties, descriptor.OneOf, id => descriptor.Properties.FirstOrDefault(property => property.Id == id) is { } property ? node.ValueOf(property) : null)
            .Select(issue => issue.On(node.Id, issue.Path)));
        issues.AddRange(VariableIssues(node));
        issues.AddRange(LoopIssues(node));
        return issues;
    }

    /// <summary>Lists the problems of one property value, as its field shows them.</summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The issues, each with the property's id as its path; empty when there are none.</returns>
    public IReadOnlyList<ValidationIssue> IssuesOf(PropertyDescriptor property, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (value is null && !property.Required)
        {
            return [];
        }

        var issues = PropertyRules.Check(property, value).ToList();
        if (property.Editor == Editors.Expression)
        {
            // An Expression field is read with Core's parser, the one the engine evaluates with (R1.49).
            issues.AddRange(ExpressionCheck.Check(property, ReferenceRules.Texts(value).FirstOrDefault(), Names, SetNames(), Nodes.Select(node => node.Label ?? node.Id)));
            return issues;
        }

        if ((ReferenceRules.Check(property, value) ?? ReferenceRules.Misplaced(property, value)) is { } misused)
        {
            issues.Add(misused);
        }

        if (Names.Loaded)
        {
            foreach (var text in ReferenceRules.Texts(value))
            {
                issues.AddRange(MissingNames(text).Select(issue => issue.AtPath(property.Id)));
            }
        }

        return issues;
    }

    // Links that came in with a file, a template or an older widget; drawing one is refused before it is there (CheckLink).
    private IEnumerable<ValidationIssue> LinkIssues(WidgetDescriptor descriptor, ILookup<string, EditorLink> into)
    {
        foreach (var input in descriptor.Inputs)
        {
            var links = into[input.Id].ToList();
            for (var i = 0; i < links.Count; i++)
            {
                var link = links[i];
                var source = Find(link.From.WidgetId);
                if (source is not null && LostOutputsOf(source).Contains(link.From.PortId))
                {
                    yield return ValidationIssue.Error(
                        IssueCodes.UnknownPort,
                        $"\"{input.Label}\" is linked to \"{link.From.PortId}\" of {source.DisplayName}, which isn't there any more.",
                        "Link it to another output, or remove the link.");
                }
                else if (source?.Outputs.FirstOrDefault(port => port.Id == link.From.PortId) is { } output
                    && LinkRules.Types(link.From, output, link.To, input, _dataTypes, link.Name) is { } misfit)
                {
                    yield return misfit;
                }
                else if (!input.Multiple && i > 0)
                {
                    yield return LinkRules.TooMany(link.To, new Link(link.From.ToString(), link.To.ToString()) { Name = link.Name });
                }
            }
        }
    }

    private IEnumerable<ValidationIssue> MissingNames(string text) => ReferenceSyntax.All.Where(syntax => syntax.HasReferences(text)).SelectMany(syntax =>
    {
        var known = syntax == ReferenceSyntax.Variable ? Names.AllVariables
            : syntax == ReferenceSyntax.ApiKey ? Names.ApiKeys
            : syntax == ReferenceSyntax.Store ? Names.Stores
            : Names.Ontologies;
        return syntax.ReferencedNames(text)
            .Where(name => !known.Contains(name) && !(syntax == ReferenceSyntax.Variable && SetNames().Contains(name)))
            .Select(name => ReferenceRules.Missing(syntax, name));
    });

    // The variables the workflow sets while it runs (Set Variable, Variables), which count as known, as on the server.
    private HashSet<string> SetNames()
    {
        if (_setNames is null || _setNamesAt != Changes)
        {
            _setNames = _nodes.SelectMany(node => node.Descriptor?.VariableNames(node.Properties) ?? []).ToHashSet(ReferenceNames.Comparer);
            _setNamesAt = Changes;
        }

        return _setNames;
    }

    /// <summary>Describes a property's value in words, as an Auto chip shows it (R1.50).</summary>
    /// <param name="node">The widget.</param>
    /// <param name="property">The property.</param>
    /// <returns>The value, such as <c>0.7</c>, <c>On</c> or <c>Not set</c>.</returns>
    public static string Describe(EditorNode node, PropertyDescriptor property)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node.ValueOf(property) switch
        {
            null => "Not set",
            JsonValue value when value.GetValueKind() == JsonValueKind.True => "On",
            JsonValue value when value.GetValueKind() == JsonValueKind.False => "Off",
            JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>() is { Length: > 0 } text ? Shorten(text) : "Not set",
            JsonObject { Count: 0 } or JsonArray { Count: 0 } => "None",
            JsonArray names when property.Editor == Editors.Tools => Shorten(string.Join(", ", names)),
            JsonArray rows when property.Editor == Editors.Variables => Shorten(string.Join(", ", VariableRow.ReadAll(rows).Select(row => row.Name))),
            JsonObject table when property.Editor == Editors.KeyValue => string.Join(", ", table.Select(pair => pair.Key)),
            var other => Shorten(other.ToJsonString()),
        };
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : string.Concat(text.AsSpan(0, 39), "…");
}

/// <summary>The workspace's names that widgets refer to by reference sign.</summary>
/// <param name="Variables">Variable names (<c>$var:</c>).</param>
/// <param name="ApiKeys">API key names (<c>$api:</c>); never their values.</param>
/// <param name="Stores">Document store names (<c>$store:</c>).</param>
/// <param name="Loaded">Whether the names were loaded; until then no reference counts as missing.</param>
public sealed record WorkspaceNames(IReadOnlySet<string> Variables, IReadOnlySet<string> ApiKeys, IReadOnlySet<string> Stores, bool Loaded = true)
{
    /// <summary>Ontology names (<c>$onto:</c>).</summary>
    public IReadOnlySet<string> Ontologies { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The project's variables, which come before the workspace's of the same name (R9.8).</summary>
    public IReadOnlySet<string> Project { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every name <c>$var:</c> finds without a widget that sets it: the project's and the workspace's.</summary>
    public IReadOnlySet<string> AllVariables => Project.Count == 0 ? Variables : new HashSet<string>(Variables.Concat(Project), StringComparer.OrdinalIgnoreCase);

    /// <summary>These names with a project's variables.</summary>
    /// <param name="configuration">The project's Configuration.</param>
    /// <returns>The names.</returns>
    public WorkspaceNames WithProject(ProjectConfiguration? configuration) =>
        this with { Project = new HashSet<string>((configuration?.Variables ?? []).Select(variable => variable.Name), StringComparer.OrdinalIgnoreCase) };

    /// <summary>Gets the names before they are loaded.</summary>
    public static WorkspaceNames Empty { get; } = new(new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), Loaded: false);

    /// <summary>Creates the names, compared without regard to case as the name rule says (DEC-041).</summary>
    /// <param name="variables">Variable names.</param>
    /// <param name="apiKeys">API key names.</param>
    /// <param name="stores">Document store names.</param>
    /// <param name="ontologies">Ontology names.</param>
    /// <returns>The names.</returns>
    public static WorkspaceNames Of(IEnumerable<string> variables, IEnumerable<string> apiKeys, IEnumerable<string> stores, IEnumerable<string>? ontologies = null) => new(
        new HashSet<string>(variables, StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(apiKeys, StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(stores, StringComparer.OrdinalIgnoreCase))
    {
        Ontologies = new HashSet<string>(ontologies ?? [], StringComparer.OrdinalIgnoreCase),
    };
}
