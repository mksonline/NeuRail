namespace NeuRail.Web.Client.Api;

/// <summary>A page of the workspace's ontologies.</summary>
/// <param name="Items">The ontologies on this page, by name.</param>
/// <param name="Total">How many match in all.</param>
/// <param name="Page">The page served, from 1.</param>
/// <param name="PageSize">Ontologies per page.</param>
public sealed record OntologyPageDto(IReadOnlyList<OntologySummaryDto> Items, int Total, int Page, int PageSize) : IListPageDto;
