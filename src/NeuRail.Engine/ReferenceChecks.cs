using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Expressions;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// The checks of references and expressions that need no workspace: an Expression field that can't be read (FCH3007),
/// <c>$api:</c> outside a property that sends to a server (FCH3008), and a <c>$var:</c>, <c>$api:</c> or <c>$store:</c>
/// without a valid name (FCH3003). Whether the names exist is the host's check, before a run.
/// </summary>
internal static class ReferenceChecks
{
    /// <summary>Checks a widget's properties.</summary>
    /// <param name="descriptor">The widget's descriptor.</param>
    /// <param name="properties">The widget's properties from the file.</param>
    /// <returns>The issues, with paths relative to the properties.</returns>
    public static IEnumerable<ValidationIssue> Check(WidgetDescriptor descriptor, JsonObject? properties)
    {
        if (properties is null)
        {
            yield break;
        }

        foreach (var property in descriptor.Properties)
        {
            var texts = properties[property.Id] switch
            {
                JsonValue value when value.GetValueKind() == JsonValueKind.String => [value.GetValue<string>()],
                JsonObject pairs => pairs.Select(pair => pair.Value).OfType<JsonValue>()
                    .Where(value => value.GetValueKind() == JsonValueKind.String).Select(value => value.GetValue<string>()).ToList(),
                _ => (List<string>)[],
            };
            foreach (var text in texts)
            {
                if (Check(property, text, properties[property.Id] is JsonObject) is { } issue)
                {
                    yield return issue.AtPath(property.Id);
                    break;
                }
            }
        }
    }

    private static ValidationIssue? Check(PropertyDescriptor property, string text, bool isPairs)
    {
        if (property.Editor == Editors.Expression)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                Expression.Parse(text);
                return null;
            }
            catch (ExpressionException exception)
            {
                return ValidationIssue.Error(IssueCodes.InvalidExpression, $"\"{property.Label}\": {exception.Message}", "Correct the expression in the widget.");
            }
        }

        if (ReferenceSyntax.ApiKey.HasReferences(text) && (isPairs || !property.SendsToServer))
        {
            return ValidationIssue.Error(
                IssueCodes.ApiKeyNotAllowedHere,
                $"\"{property.Label}\" refers to an API key, but it doesn't send its value to a server.",
                "Use $api: only in a property that sends to a server, and keep other text free of it.");
        }

        var invalid = ReferenceSyntax.All.FirstOrDefault(syntax => syntax.Tokenize(text).Any(token => token.Kind == ReferenceTokenKind.Invalid));
        return invalid is null
            ? null
            : ValidationIssue.Error(
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\": {invalid.Prefix} needs a {invalid.Resource} name right after it.",
                $"Write {invalid.Prefix}Name, with a name of letters, digits or _ that starts with a letter or _.");
    }
}
