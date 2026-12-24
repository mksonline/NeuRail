using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The browser's own checks behind a card's badge (R1.27): what a widget still needs before it can run, found at once,
/// without the server. A required property, a number out of range and an unlinked required input use the server's code
/// and words (R4.13; <c>WidgetValidator</c> and the engine's graph check), so the server's Check repeats them unseen;
/// <c>ServerWordingTests</c> holds the two sides together until the rules themselves move to Core (AR-F13, M25).
/// </summary>
public sealed partial class EditorModel
{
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
            return [ValidationIssue.Error(IssueCodes.UnknownWidgetType, $"This server doesn't offer the widget type {node.Type}. Remove the widget, or install the widget it needs.")];
        }

        var issues = new List<ValidationIssue>();
        if (node.Version > descriptor.Version)
        {
            issues.Add(NewerVersion.Issue(node.Id, node.Version, descriptor));
        }

        foreach (var input in descriptor.Inputs.Where(input => input.Required && LinksInto(node.Id, input.Id).Count == 0))
        {
            issues.Add(ValidationIssue.Error(IssueCodes.RequiredInputNotLinked, $"The input \"{input.Label}\" of widget \"{node.Id}\" isn't linked.", "Link an upstream widget to it."));
        }

        foreach (var property in descriptor.Properties)
        {
            issues.AddRange(IssuesOf(property, node.ValueOf(property)));
        }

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
        var issues = new List<ValidationIssue>();
        if (property.Required && IsEmpty(value))
        {
            issues.Add(ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, $"\"{property.Label}\" is required.", $"Set it in the widget, or under \"{property.Id}\" in the file.").AtPath(property.Id));
        }

        if (JsonNumbers.TryGetDouble(value, out var amount)
            && ((property.Min is { } min && amount < min) || (property.Max is { } max && amount > max)))
        {
            issues.Add(ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"\"{property.Label}\" must be {Range(property)}.", "Choose a value in that range.").AtPath(property.Id));
        }

        if (property.Editor == Editors.Expression)
        {
            // An Expression field is read with Core's parser, the one the engine evaluates with (R1.49).
            var expression = value is JsonValue text && text.TryGetValue<string>(out var typed) ? typed : null;
            issues.AddRange(ExpressionCheck.Check(expression, Names, Nodes.Select(node => node.Label ?? node.Id)).Select(issue => issue.AtPath(property.Id)));
            return issues;
        }

        foreach (var text in Texts(value))
        {
            issues.AddRange(ReferenceIssues(property, text));
        }

        return issues;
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
            JsonObject table when property.Editor == Editors.KeyValue => string.Join(", ", table.Select(pair => pair.Key)),
            var other => Shorten(other.ToJsonString()),
        };
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : string.Concat(text.AsSpan(0, 39), "…");

    private IEnumerable<ValidationIssue> ReferenceIssues(PropertyDescriptor property, string text)
    {
        foreach (var syntax in ReferenceSyntax.All)
        {
            foreach (var token in syntax.Tokenize(text))
            {
                if (token.Kind == ReferenceTokenKind.Invalid)
                {
                    yield return ValidationIssue.Error(
                        IssueCodes.InvalidPropertyValue,
                        $"{property.Label}: {syntax.Prefix} needs a {syntax.Resource} name right after it. Pick one with the field's picker.").AtPath(property.Id);
                }
                else if (token.Kind == ReferenceTokenKind.Reference && Issue(property, syntax, token.Name!) is { } issue)
                {
                    yield return issue.AtPath(property.Id);
                }
            }
        }
    }

    private ValidationIssue? Issue(PropertyDescriptor property, ReferenceSyntax syntax, string name)
    {
        if (syntax == ReferenceSyntax.ApiKey && !property.SendsToServer)
        {
            return ValidationIssue.Error(
                IssueCodes.ApiKeyNotAllowedHere,
                $"{property.Label} can't hold an API key ({syntax.Reference(name)}): only fields that send their value to a server can.");
        }

        if (syntax == ReferenceSyntax.Store && property.Editor != Editors.Store)
        {
            return ValidationIssue.Error(
                IssueCodes.InvalidPropertyValue,
                $"{property.Label} can't hold a document store ({syntax.Reference(name)}): use the widget's store field.");
        }

        var (names, page, code) = syntax == ReferenceSyntax.Variable ? (Names.Variables, "Variables", IssueCodes.VariableNotFound)
            : syntax == ReferenceSyntax.ApiKey ? (Names.ApiKeys, "API Keys", IssueCodes.ApiKeyNotFound)
            : syntax == ReferenceSyntax.Ontology ? (Names.Ontologies, "Ontologies", IssueCodes.OntologyNotFound)
            : (Names.Stores, "Document Stores", IssueCodes.StoreNotFound);
        return Names.Loaded && !names.Contains(name)
            ? ValidationIssue.Error(code, $"{property.Label} refers to the {syntax.Resource} {name}, which doesn't exist. Add it on the {page} page, or pick another.")
            : null;
    }

    private static IEnumerable<string> Texts(JsonNode? value) => value switch
    {
        JsonValue text when text.GetValueKind() == JsonValueKind.String => [text.GetValue<string>()],
        JsonObject table => table.Select(pair => pair.Value).OfType<JsonValue>().Where(text => text.GetValueKind() == JsonValueKind.String).Select(text => text.GetValue<string>()),
        _ => [],
    };

    private static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonValue text when text.GetValueKind() == JsonValueKind.String => string.IsNullOrWhiteSpace(text.GetValue<string>()),
        JsonObject file => file.Count == 0,
        JsonArray list => list.Count == 0,
        _ => false,
    };

    private static string Range(PropertyDescriptor property) => (property.Min, property.Max) switch
    {
        ({ } min, { } max) => string.Create(CultureInfo.InvariantCulture, $"a number from {min} to {max}"),
        ({ } min, null) => string.Create(CultureInfo.InvariantCulture, $"at least {min}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"at most {property.Max}"),
    };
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
