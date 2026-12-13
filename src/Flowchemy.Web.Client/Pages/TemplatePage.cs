using Flowchemy.Web.Client.Api;

namespace Flowchemy.Web.Client.Pages;

/// <summary>A page of the Marketplace's templates, cut from the full list in the browser (a workspace has at most 200).</summary>
/// <param name="Items">The templates on this page.</param>
/// <param name="Total">How many match the search and category.</param>
/// <param name="Page">The page served, counted from 1.</param>
/// <param name="PageSize">The templates per page.</param>
/// <param name="Categories">The categories of the templates that match the search, for the category filter.</param>
public sealed record TemplatePage(IReadOnlyList<TemplateDto> Items, int Total, int Page, int PageSize, IReadOnlyList<string> Categories) : IListPageDto;
