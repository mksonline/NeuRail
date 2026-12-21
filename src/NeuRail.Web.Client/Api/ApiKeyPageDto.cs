namespace NeuRail.Web.Client.Api;

/// <summary>A page of the API key list.</summary>
/// <param name="Items">The keys on the page, by name.</param>
/// <param name="Total">How many keys match the search, on all pages.</param>
/// <param name="Page">The page served, counted from 1: the last page when the one asked for is past the end.</param>
/// <param name="PageSize">The page size used.</param>
public sealed record ApiKeyPageDto(IReadOnlyList<ApiKeyDto> Items, int Total, int Page, int PageSize) : IListPageDto;
