using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Web.Client.Api;

/// <summary>One problem with an ontology document, and where it is in the text.</summary>
/// <param name="Issue">The problem, with its FCH code and its path, such as <c>classes.Customer.slots[2]</c>.</param>
/// <param name="Span">Where it is in the text; <see langword="null"/> when the path has no position.</param>
public sealed record OntologyIssueDto(ValidationIssue Issue, OntologySpan? Span);
