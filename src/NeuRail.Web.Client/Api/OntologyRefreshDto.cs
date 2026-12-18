namespace NeuRail.Web.Client.Api;

/// <summary>Refreshes an ontology's suggested baseline from its sources.</summary>
/// <param name="Sources">The sources to read, at most 10.</param>
/// <param name="Assistant">
/// Optional: an assistant's name, whose model drafts what a store's documents are about. Without one, a store gets one
/// card to describe by hand; a Confidential store gets the model only when it is local.
/// </param>
public sealed record OntologyRefreshDto(IReadOnlyList<OntologySourceDto> Sources, string? Assistant = null);
