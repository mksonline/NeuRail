using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Expressions;
using NeuRail.Core.References;
using NeuRail.Core.Variables;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Validation;

/// <summary>
/// The rules for references and expressions in a property (R7.13, DEC-146), for the browser and the server: an expression
/// that can't be read (FCH3007), <c>$api:</c> in a property that sends to no server (FCH3008), a sign without a valid name
/// and <c>$store:</c> outside a store field (FCH3003), and the words for a name the workspace doesn't have
/// (FCH5004, FCH5005, FCH5013, FCH5014). Which names exist is the caller's to say.
/// </summary>
public static class ReferenceRules
{
    /// <summary>Checks the references or the expression in one value, without asking which names exist.</summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The first problem, with the property's id as its path, or <see langword="null"/>.</returns>
    public static ValidationIssue? Check(PropertyDescriptor property, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        foreach (var text in Texts(value))
        {
            // Read on every key press, so a text without any sign is let go at once.
            if ((property.Editor == Editors.Expression || ReferenceSyntax.MayRefer(text)) && Check(property, text, isPairs: value is JsonObject) is { } issue)
            {
                return issue.AtPath(property.Id);
            }
        }

        return null;
    }

    /// <summary>
    /// Checks that a value holds <c>$store:</c> only where a store is picked: anywhere else nothing would read it. It stops
    /// a run and shows in Check and in the editor; an import doesn't ask.
    /// </summary>
    /// <param name="property">The property.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The error, with the property's id as its path, or <see langword="null"/>.</returns>
    public static ValidationIssue? Misplaced(PropertyDescriptor property, JsonNode? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.Editor != Editors.Store && property.Editor != Editors.Expression && Texts(value).Any(text => ReferenceSyntax.Store.HasReferences(text) && ReferenceSyntax.Store.ReferencedNames(text).Count > 0)
            ? ValidationIssue.Error(
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\" can't hold a document store.",
                "Pick the store in the widget's store field, and take $store: out of this one.").AtPath(property.Id)
            : null;
    }

    /// <summary>The issue for an expression that can't be read.</summary>
    /// <param name="property">The property.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <returns>The error, with the property's id as its path.</returns>
    public static ValidationIssue Unreadable(PropertyDescriptor property, ExpressionProblem problem)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(problem);
        return ValidationIssue.Error(IssueCodes.InvalidExpression, $"\"{property.Label}\": {problem.Message}", "Correct the expression in the widget.").AtPath(property.Id);
    }

    /// <summary>The texts a value holds: itself, or each value of a table.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The texts; none for a number, a switch or a list.</returns>
    public static IEnumerable<string> Texts(JsonNode? value) => value switch
    {
        JsonValue text when text.GetValueKind() == JsonValueKind.String => [text.GetValue<string>()],
        JsonObject pairs => pairs.Select(pair => pair.Value).OfType<JsonValue>().Where(text => text.GetValueKind() == JsonValueKind.String).Select(text => text.GetValue<string>()),
        _ => [],
    };

    /// <summary>The issue for a row of Variables whose value the project or the workspace doesn't have (R9.9).</summary>
    /// <param name="row">The row, from the project or the workspace.</param>
    /// <param name="severity">An error where it stops a run; a warning on import.</param>
    /// <returns>The issue, without a path.</returns>
    public static ValidationIssue MissingShared(VariableRow row, IssueSeverity severity = IssueSeverity.Error)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.From == VariableSource.Project
            ? new ValidationIssue(IssueCodes.VariableNotFound, severity, $"The project has no variable named {row.Name}.", "Add it in the project's Configuration, or take the value from somewhere else.")
            : new ValidationIssue(IssueCodes.VariableNotFound, severity, $"The workspace has no variable named {row.Name} with a value.", "Add it on the Variables page, or take the value from somewhere else.");
    }

    /// <summary>The issue for a reference to a name the workspace doesn't have.</summary>
    /// <param name="syntax">The reference's sign.</param>
    /// <param name="name">The name.</param>
    /// <param name="severity">An error where it stops a run; a warning on import.</param>
    /// <returns>The issue, without a path.</returns>
    public static ValidationIssue Missing(ReferenceSyntax syntax, string name, IssueSeverity severity = IssueSeverity.Error)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        var (code, advice) = syntax == ReferenceSyntax.Variable ? (IssueCodes.VariableNotFound, "Add it on the Variables page, set it with a Set Variable widget, or fix the name.")
            : syntax == ReferenceSyntax.ApiKey ? (IssueCodes.ApiKeyNotFound, "Add it on the Credentials page, or pick another key.")
            : syntax == ReferenceSyntax.Store ? (IssueCodes.StoreNotFound, "Add it on the Document Stores page, or pick another store.")
            : (IssueCodes.OntologyNotFound, "Add it on the Ontologies page, or pick another ontology.");
        return new ValidationIssue(code, severity, $"This workspace has no {syntax.Resource} named \"{name}\".", advice);
    }

    private static ValidationIssue? Check(PropertyDescriptor property, string text, bool isPairs)
    {
        if (property.Editor == Editors.Expression)
        {
            return string.IsNullOrWhiteSpace(text) || Expression.Analyze(text).Problems is not [var problem, ..] ? null : Unreadable(property, problem);
        }

        if (ReferenceSyntax.ApiKey.HasReferences(text) && (isPairs || !property.SendsToServer))
        {
            return ValidationIssue.Error(
                IssueCodes.ApiKeyNotAllowedHere,
                $"\"{property.Label}\" refers to an API key, but it doesn't send its value to a server.",
                "Use $api: only in a property that sends to a server, and keep other text free of it.");
        }

        return ReferenceSyntax.All.FirstOrDefault(syntax => syntax.HasReferences(text) && syntax.Tokenize(text).Any(token => token.Kind == ReferenceTokenKind.Invalid)) is { } invalid
            ? ValidationIssue.Error(
                IssueCodes.InvalidPropertyValue,
                $"\"{property.Label}\": {invalid.Prefix} needs a {invalid.Resource} name right after it.",
                $"Write {invalid.Prefix}Name, with a name of letters, digits or _ that starts with a letter or _.")
            : null;
    }
}
