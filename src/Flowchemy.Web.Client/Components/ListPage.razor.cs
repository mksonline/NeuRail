using System.Globalization;
using Flowchemy.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace Flowchemy.Web.Client.Components;

/// <summary>
/// The frame of the landing-style list pages (Projects, Variables; the owner's Figma design): the one-row header with
/// the title, search (Ctrl+F), the tiles or list switch and Add New; the error, loading and empty states; the tiles or
/// the list the page fills in; and the pager with its "Items 1 to 6 of 8" range. Its styles cover the tiles and rows
/// too (accent colours, chips, the stretched link), so every list page looks the same.
/// </summary>
public sealed partial class ListPage
{
    /// <summary>The page title, such as "Projects".</summary>
    [Parameter, EditorRequired]
    public string Title { get; set; } = string.Empty;

    /// <summary>The line under the title.</summary>
    [Parameter]
    public string? Subtitle { get; set; }

    /// <summary>The search text.</summary>
    [Parameter]
    public string SearchText { get; set; } = string.Empty;

    /// <summary>Called as the user types (debounced).</summary>
    [Parameter]
    public EventCallback<string> SearchTextChanged { get; set; }

    /// <summary>The search box's placeholder, which says what it searches.</summary>
    [Parameter]
    public string? SearchPlaceholder { get; set; }

    /// <summary>The search box's accessible name, such as "Search projects".</summary>
    [Parameter]
    public string? SearchLabel { get; set; }

    /// <summary>Tiles or list.</summary>
    [Parameter]
    public ListView View { get; set; }

    /// <summary>Called when the user switches the view.</summary>
    [Parameter]
    public EventCallback<ListView> ViewChanged { get; set; }

    /// <summary>Called by Add New.</summary>
    [Parameter]
    public EventCallback OnAdd { get; set; }

    /// <summary>Whether to show Add New; the Marketplace has none, since templates come from Save as template.</summary>
    [Parameter]
    public bool ShowAdd { get; set; } = true;

    /// <summary>Replaces Add New with a menu, such as the Projects page's Blank project or From a template (R1.42).</summary>
    [Parameter]
    public RenderFragment? AddMenu { get; set; }

    /// <summary>Filters shown under the header, such as the Marketplace's categories.</summary>
    [Parameter]
    public RenderFragment? Filters { get; set; }

    /// <summary>Whether a call is running, which disables Add New.</summary>
    [Parameter]
    public bool Busy { get; set; }

    /// <summary>The message of the last failed call, if any.</summary>
    [Parameter]
    public string? Error { get; set; }

    /// <summary>How many items match the search on all pages; <see langword="null"/> while the first page loads.</summary>
    [Parameter]
    public int? Total { get; set; }

    /// <summary>The page shown, counted from 1.</summary>
    [Parameter]
    public int Page { get; set; } = 1;

    /// <summary>Items per page.</summary>
    [Parameter]
    public int PageSize { get; set; } = 1;

    /// <summary>How many items the page shows.</summary>
    [Parameter]
    public int ItemCount { get; set; }

    /// <summary>Called when the user picks another page.</summary>
    [Parameter]
    public EventCallback<int> PageChanged { get; set; }

    /// <summary>What to say when there are no items at all, such as "No projects yet. Press Add New to create one."</summary>
    [Parameter]
    public string EmptyText { get; set; } = string.Empty;

    /// <summary>What to say when nothing matches the search.</summary>
    [Parameter]
    public string NoMatchText { get; set; } = "Nothing matches the search.";

    /// <summary>The tiles (<c>article class="tile …"</c>), shown in the tiles view.</summary>
    [Parameter]
    public RenderFragment? Tiles { get; set; }

    /// <summary>The list's header row, shown in the list view.</summary>
    [Parameter]
    public RenderFragment? ListHead { get; set; }

    /// <summary>The list's rows (<c>tr class="row …"</c>), shown in the list view.</summary>
    [Parameter]
    public RenderFragment? ListRows { get; set; }

    private int PageCount => Math.Max(1, ((Total ?? 0) + PageSize - 1) / Math.Max(1, PageSize));

    private string Range
    {
        get
        {
            var first = ((Page - 1) * PageSize) + 1;
            return string.Create(CultureInfo.CurrentCulture, $"Items {first} to {first + ItemCount - 1} of {Total}");
        }
    }

    /// <summary>How many tile colours there are (<c>accent-0</c> to <c>accent-7</c> in the shared styles).</summary>
    public const int AccentCount = 8;

    /// <summary>The tile colour of an item: stable for its id, and spread over <see cref="AccentCount"/> colours.</summary>
    /// <param name="id">The item's id.</param>
    /// <returns>A number from 0 to <see cref="AccentCount"/> − 1.</returns>
    public static int AccentOf(Guid id) => (int)((uint)id.GetHashCode() % AccentCount);

    /// <summary>The date and time of a change, such as "1 Dec 2026, 09:12", in the user's culture and time zone.</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>The text.</returns>
    public static string Updated(DateTime utc)
    {
        var local = utc.ToLocalTime();
        return string.Create(CultureInfo.CurrentCulture, $"{local:d MMM yyyy}, {local:t}");
    }
}
