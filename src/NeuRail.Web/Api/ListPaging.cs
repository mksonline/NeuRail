using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The paging of the workspace lists (projects, variables, API keys, document stores): pages counted from 1, a page size up to
/// <see cref="MaxPageSize"/>, and the last page served when the one asked for is past the end (after a delete).
/// </summary>
internal static class ListPaging
{
    /// <summary>The page size when a list request names none.</summary>
    public const int DefaultPageSize = 12;

    /// <summary>The largest page size a list request may ask for.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Checks a list request's page and page size.</summary>
    /// <param name="page">The page asked for, or <see langword="null"/> for the first.</param>
    /// <param name="pageSize">The page size asked for, or <see langword="null"/> for <see cref="DefaultPageSize"/>.</param>
    /// <param name="items">What the list holds, in words, such as "variables".</param>
    /// <returns>The problem to answer with, or <see langword="null"/> when the request is fine.</returns>
    public static ValidationProblem? Validate(int? page, int? pageSize, string items)
    {
        var errors = new Dictionary<string, string[]>();
        if (page < 1)
        {
            errors["page"] = ["Pages are counted from 1."];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"Ask for 1 to {MaxPageSize} {items} per page."];
        }

        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors, title: $"The {items[..^1]} list request has problems.");
    }

    /// <summary>The page of a list to serve.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="matches">Every matching item, in list order.</param>
    /// <param name="page">The page asked for, already validated.</param>
    /// <param name="pageSize">The page size asked for, already validated.</param>
    /// <returns>The items on the served page, the served page and the page size used.</returns>
    public static (List<T> Items, int Page, int PageSize) Slice<T>(IReadOnlyList<T> matches, int? page, int? pageSize)
    {
        var size = pageSize ?? DefaultPageSize;
        var lastPage = Math.Max(1, (matches.Count + size - 1) / size);
        var served = Math.Min(page ?? 1, lastPage);
        return ([.. matches.Skip((served - 1) * size).Take(size)], served, size);
    }

    /// <summary>
    /// Serves a page of a workspace list: loads every row, keeps those with a searched field that contains the search
    /// text (case-insensitive for every script, unlike SQLite), orders them and slices the page. A workspace's rows are
    /// few enough for this: each list has a per-workspace cap.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="rows">The workspace's rows.</param>
    /// <param name="search">The search text, or <see langword="null"/> or blank for every row.</param>
    /// <param name="searched">The fields of a row the search looks in.</param>
    /// <param name="order">Puts the matching rows in list order.</param>
    /// <param name="page">The page asked for, already validated.</param>
    /// <param name="pageSize">The page size asked for, already validated.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The rows on the served page, how many rows match, the served page and the page size used.</returns>
    public static async Task<(List<T> Items, int Total, int Page, int PageSize)> PageAsync<T>(
        IQueryable<T> rows, string? search, Func<T, IEnumerable<string?>> searched, Func<IEnumerable<T>, IEnumerable<T>> order,
        int? page, int? pageSize, CancellationToken cancellationToken)
        where T : class
    {
        var text = search?.Trim();
        var all = await rows.AsNoTracking().ToListAsync(cancellationToken);
        var matches = order(string.IsNullOrEmpty(text)
            ? all
            : all.Where(row => searched(row).Any(field => field?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))).ToList();
        var (items, served, size) = Slice(matches, page, pageSize);
        return (items, matches.Count, served, size);
    }
}
