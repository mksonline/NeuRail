namespace NeuRail.Web.Client.Api;

/// <summary>A page of the project list (DEC-029).</summary>
/// <param name="Items">The projects on the page, most recently changed first.</param>
/// <param name="Total">How many projects match the search, on all pages.</param>
/// <param name="Page">The page served, counted from 1: the last page when the one asked for is past the end.</param>
/// <param name="PageSize">The page size used.</param>
public sealed record ProjectPageDto(IReadOnlyList<ProjectDto> Items, int Total, int Page, int PageSize) : IListPageDto;
