namespace NeuRail.Web.Client.Api;

/// <summary>Refreshes an ontology's suggested baseline from its sources.</summary>
/// <param name="Sources">The sources to read, at most 10.</param>
public sealed record OntologyRefreshDto(IReadOnlyList<OntologySourceDto> Sources);
