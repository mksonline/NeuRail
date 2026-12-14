namespace NeuRail.Web.Client.Api;

/// <summary>A page of the variable list.</summary>
/// <param name="Items">The variables on the page, by name.</param>
/// <param name="Total">How many variables match the search, on all pages.</param>
/// <param name="Page">The page served, counted from 1: the last page when the one asked for is past the end.</param>
/// <param name="PageSize">The page size used.</param>
public sealed record VariablePageDto(IReadOnlyList<VariableDto> Items, int Total, int Page, int PageSize) : IListPageDto;
