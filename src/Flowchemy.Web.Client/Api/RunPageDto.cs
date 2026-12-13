namespace Flowchemy.Web.Client.Api;

/// <summary>A page of stored runs, newest first.</summary>
/// <param name="Items">The runs on this page.</param>
/// <param name="Total">How many runs match the filters.</param>
/// <param name="Page">The page served, counted from 1.</param>
/// <param name="PageSize">The runs per page.</param>
public sealed record RunPageDto(IReadOnlyList<RunSummaryDto> Items, int Total, int Page, int PageSize) : IListPageDto;
