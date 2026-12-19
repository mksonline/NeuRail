namespace NeuRail.Web.Client.Api;

/// <summary>An ontology in the list: its name and counts, without the document.</summary>
/// <param name="Id">The ontology id.</param>
/// <param name="Name">The name.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Things">How many things (classes) it has; 0 when the document doesn't read.</param>
/// <param name="Drafts">How many of them are drafts.</param>
/// <param name="HasSuggested">Whether it has a suggested baseline.</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
/// <param name="UpdatedBy">Who last changed it.</param>
/// <param name="Errors">How many errors its document has (layers 1–3, without the server's sources); 1 when it doesn't read.</param>
/// <param name="Warnings">How many warnings it has.</param>
public sealed record OntologySummaryDto(
    Guid Id, string Name, string? Description, int Things, int Drafts, bool HasSuggested, DateTime UpdatedAt, string? UpdatedBy, int Errors = 0, int Warnings = 0);
