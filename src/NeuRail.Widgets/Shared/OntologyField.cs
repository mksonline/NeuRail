using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// The ontology field shared by Data Table, Data Source and Data Map (rule of two): it holds <c>$onto:Name</c>
/// (<see cref="OntologyReference"/>, R2.21).
/// </summary>
internal static class OntologyField
{
    /// <summary>The ontology's name from the field's text, or <see langword="null"/> when it is empty or holds anything else.</summary>
    public static string? NameOf(string? field) =>
        !string.IsNullOrWhiteSpace(field) && OntologyReference.TryParse(field.Trim(), out var reference) ? reference!.Name : null;

    /// <summary>An error when the field has text that isn't exactly one <c>$onto:Name</c>.</summary>
    public static ValidationIssue? Check(string? field, string propertyId) =>
        !string.IsNullOrWhiteSpace(field) && NameOf(field) is null
            ? ValidationIssue.Error(
                    IssueCodes.InvalidPropertyValue,
                    "The ontology is one name, as in $onto:Sales.",
                    "Pick an ontology from the field's list, or clear the field.")
                .AtPath(propertyId)
            : null;
}
