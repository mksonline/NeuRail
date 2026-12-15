using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The base of the workspace list pages laid out with <see cref="Components.ListPage"/> (projects, variables, API keys,
/// document stores): a search, pages, the tiles or list view the user prefers (DEC-028) and a reload that shows only
/// the answer to the newest request. Pages implement <see cref="FetchAsync"/> with their page size.
/// </summary>
/// <typeparam name="TPage">The API's page of the list, such as <see cref="ProjectPageDto"/>.</typeparam>
public abstract class PagedListPageBase<TPage> : ApiPageBase
    where TPage : class, IListPageDto
{
    private int _listVersion;

    /// <summary>The user's preferences, which hold the tiles or list choice.</summary>
    [Inject]
    protected UserPreferencesState Preferences { get; set; } = default!;

    /// <summary>The dialogs, for adding, editing and confirming deletes.</summary>
    [Inject]
    protected IDialogService Dialogs { get; set; } = default!;

    /// <summary>The page of the list shown, or <see langword="null"/> before the first answer.</summary>
    protected TPage? Result { get; private set; }

    /// <summary>The search text.</summary>
    protected string SearchText { get; private set; } = string.Empty;

    /// <summary>The page shown, counted from 1.</summary>
    protected int CurrentPage { get; private set; } = 1;

    /// <summary>Tiles or a list.</summary>
    protected ListView View { get; private set; }

    /// <inheritdoc />
    protected override void OnInitialized() => View = Preferences.Current.ProjectView;

    /// <inheritdoc />
    protected override Task LoadAsync() => ReloadAsync();

    /// <summary>Asks the API for a page of the list.</summary>
    /// <param name="search">The search text; empty for every item.</param>
    /// <param name="page">The page, counted from 1.</param>
    /// <param name="cancellationToken">Cancelled when the page goes away.</param>
    /// <returns>The page the server served.</returns>
    protected abstract Task<TPage> FetchAsync(string search, int page, CancellationToken cancellationToken);

    /// <summary>Searches from the first page.</summary>
    /// <param name="text">The search text.</param>
    /// <returns>A task that completes when the list is loaded or the load failed.</returns>
    protected Task SearchAsync(string text)
    {
        SearchText = text;
        CurrentPage = 1;
        return RunAsync(ReloadAsync);
    }

    /// <summary>Shows another page.</summary>
    /// <param name="page">The page, counted from 1.</param>
    /// <returns>A task that completes when the list is loaded or the load failed.</returns>
    protected Task GoToPageAsync(int page)
    {
        CurrentPage = page;
        return RunAsync(ReloadAsync);
    }

    /// <summary>Switches between tiles and a list and saves the choice as the user's preference.</summary>
    /// <param name="view">The view.</param>
    /// <returns>A task that completes when the preference is saved or saving failed.</returns>
    protected Task ChangeViewAsync(ListView view) => RunAsync(() =>
    {
        View = view;
        return Preferences.SaveAsync(new PreferencesChangeDto(ProjectView: view), PageToken);
    });

    /// <summary>
    /// Loads the current page again. Searches overlap while the user types; only the answer to the newest request is
    /// shown. The server serves the last page when the one asked for is gone (after a delete), so the page number
    /// follows its answer. Call it inside <see cref="ApiPageBase.RunAsync"/>.
    /// </summary>
    /// <returns>A task that completes when the list is loaded.</returns>
    protected async Task ReloadAsync()
    {
        var version = ++_listVersion;
        var result = await FetchAsync(SearchText, CurrentPage, PageToken);
        if (version == _listVersion)
        {
            Result = result;
            CurrentPage = result.Page;
        }
    }
}
