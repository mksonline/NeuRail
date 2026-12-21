namespace NeuRail.Web.Client.Api;

/// <summary>The server's check of an ontology document.</summary>
/// <param name="Issues">The problems, errors first, at most 200.</param>
public sealed record OntologyCheckResultDto(IReadOnlyList<OntologyIssueDto> Issues);
