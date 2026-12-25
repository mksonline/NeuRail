using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Security;

namespace NeuRail.Core.Validation;

/// <summary>
/// The one rule for a secret typed into a property (DEC-109): a property value that holds a typed secret
/// (<see cref="SecretText.HoldsTypedSecret"/>), such as an API key pasted into a header. Properties are stored and
/// exported as plain text, so Check warns and export refuses, both with <see cref="IssueCodes.SecretInProperty"/>.
/// An issue names the widget and the property, never the value.
/// </summary>
public static class SecretProperties
{
    /// <summary>What to do about it, for every issue of this rule.</summary>
    public const string Recommendation =
        "Keep it as an API key (Keys) and write $api:Name here, or as a variable. A value typed into a property is stored as plain text, also in the versions saved with it (History): change a key that was typed in at its provider too.";

    /// <summary>Finds the property values of a workflow that look like secrets.</summary>
    /// <param name="workflow">The workflow.</param>
    /// <param name="severity">The severity of each issue: a warning at Check, an error at export.</param>
    /// <returns>One issue per widget property, at <c>widgets[i].properties.name</c>, in widget order.</returns>
    public static IReadOnlyList<ValidationIssue> Find(WorkflowDocument workflow, IssueSeverity severity)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var issues = new List<ValidationIssue>();
        for (var index = 0; index < workflow.Widgets.Count; index++)
        {
            var node = workflow.Widgets[index];
            foreach (var (name, value) in node.Properties ?? [])
            {
                if (HoldsSecret(value))
                {
                    var widget = string.IsNullOrWhiteSpace(node.Label) ? node.Id : node.Label;
                    issues.Add(new ValidationIssue(
                        IssueCodes.SecretInProperty,
                        severity,
                        $"{widget}: the property \"{name}\" holds what looks like a secret.",
                        Recommendation)
                    {
                        Path = $"widgets[{index}].properties.{name}",
                    });
                }
            }
        }

        return issues;
    }

    // Any text inside the value counts, however deep: a header list, a table of parameters, a correction.
    private static bool HoldsSecret(JsonNode? value) => value switch
    {
        JsonValue text when text.TryGetValue<string>(out var content) => SecretText.HoldsTypedSecret(content),
        JsonObject fields => fields.Any(field => HoldsSecret(field.Value)),
        JsonArray items => items.Any(HoldsSecret),
        _ => false,
    };
}
