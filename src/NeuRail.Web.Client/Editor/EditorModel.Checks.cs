using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.References;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>The checks behind a card's warning badge (R1.27): what a widget still needs before it can run.</summary>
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
    /// <returns>Plain-language problems, each with what to do; empty when there are none.</returns>
    public IReadOnlyList<string> ProblemsOf(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Descriptor is not { } descriptor)
        {
            return [$"This server doesn't offer the widget type {node.Type}. Remove the widget, or install the widget it needs."];
        }

        var problems = new List<string>();
        foreach (var input in descriptor.Inputs.Where(input => input.Required && LinksInto(node.Id, input.Id).Count == 0))
        {
            problems.Add($"{input.Label} needs a link from another widget's output.");
        }

        foreach (var property in descriptor.Properties)
        {
            problems.AddRange(ProblemsOf(property, node.ValueOf(property)));
        }

        return problems;
    }

    /// <summary>Lists the problems of one property value, as its field shows them.</summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The problems; empty when there are none.</returns>
    public IReadOnlyList<string> ProblemsOf(PropertyDescriptor property, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        var problems = new List<string>();
        if (property.Required && IsEmpty(value))
        {
            problems.Add($"{property.Label} is required.");
        }

        if (JsonNumbers.TryGetDouble(value, out var amount)
            && ((property.Min is { } min && amount < min) || (property.Max is { } max && amount > max)))
        {
            problems.Add($"{property.Label} must be {Range(property)}.");
        }

        if (property.Editor == Editors.Expression)
        {
            return problems;
        }

        foreach (var text in Texts(value))
        {
            problems.AddRange(ReferenceProblems(property, text));
        }

        return problems;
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
            JsonObject { Count: 0 } => "None",
            JsonObject table when property.Editor == Editors.KeyValue => string.Join(", ", table.Select(pair => pair.Key)),
            var other => Shorten(other.ToJsonString()),
        };
    }

    private static string Shorten(string text) => text.Length <= 40 ? text : string.Concat(text.AsSpan(0, 39), "…");

    private IEnumerable<string> ReferenceProblems(PropertyDescriptor property, string text)
    {
        foreach (var syntax in ReferenceSyntax.All)
        {
            foreach (var token in syntax.Tokenize(text))
            {
                if (token.Kind == ReferenceTokenKind.Invalid)
                {
                    yield return $"{property.Label}: {syntax.Prefix} needs a {syntax.Resource} name right after it. Pick one with the field's picker.";
                }
                else if (token.Kind == ReferenceTokenKind.Reference && Problem(property, syntax, token.Name!) is { } problem)
                {
                    yield return problem;
                }
            }
        }
    }

    private string? Problem(PropertyDescriptor property, ReferenceSyntax syntax, string name)
    {
        if (syntax == ReferenceSyntax.ApiKey && !property.SendsToServer)
        {
            return $"{property.Label} can't hold an API key ({syntax.Reference(name)}): only fields that send their value to a server can.";
        }

        if (syntax == ReferenceSyntax.Store && property.Editor != Editors.Store)
        {
            return $"{property.Label} can't hold a document store ({syntax.Reference(name)}): use the widget's store field.";
        }

        var (names, page) = syntax == ReferenceSyntax.Variable ? (Names.Variables, "Variables")
            : syntax == ReferenceSyntax.ApiKey ? (Names.ApiKeys, "API Keys")
            : syntax == ReferenceSyntax.Ontology ? (Names.Ontologies, "Ontologies")
            : (Names.Stores, "Document Stores");
        return Names.Loaded && !names.Contains(name)
            ? $"{property.Label} refers to the {syntax.Resource} {name}, which doesn't exist. Add it on the {page} page, or pick another."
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
        _ => false,
    };

    private static string Range(PropertyDescriptor property) => (property.Min, property.Max) switch
    {
        ({ } min, { } max) => string.Create(CultureInfo.CurrentCulture, $"from {min} to {max}"),
        ({ } min, null) => string.Create(CultureInfo.CurrentCulture, $"at least {min}"),
        _ => string.Create(CultureInfo.CurrentCulture, $"at most {property.Max}"),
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
