using System.Globalization;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A document store's search index (R2.1): the connection and embedding model, the index's size, and Build or Refresh,
/// which reads only the files whose content changed and lists the files it couldn't read. Open it with
/// <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class SearchIndexDialog : Pages.ApiPageBase
{
    /// <summary>The store.</summary>
    [Parameter]
    [EditorRequired]
    public DocumentStoreDto Store { get; set; } = default!;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private IReadOnlyList<CredentialDto> Credentials { get; set; } = [];

    private SearchIndexDto? Index { get; set; }

    private IndexBuildDto? Result { get; set; }

    private string? Credential { get; set; }

    private string? Model { get; set; }

    private bool Building { get; set; }

    private string StatusText => Index switch
    {
        null => string.Empty,
        { Credential: null } => "This store has no search index yet.",
        { IndexedAt: null } => "Not built yet.",
        var index => string.Create(
            CultureInfo.CurrentCulture, $"{index.Files} files, {index.Chunks} passages. Built {ListPage.Updated(index.IndexedAt.Value)}."),
    };

    private string ResultText => Result is null ? string.Empty : string.Create(
        CultureInfo.CurrentCulture,
        $"{Result.Index.Files} of {Result.Files} files indexed: {Result.Indexed} read, {Result.Unchanged} unchanged, {Result.Removed} removed, in {Result.Seconds:0.#} s.");

    /// <summary>Opens the dialog for a store and waits until it is closed.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="store">The store.</param>
    /// <returns>A task that completes when the dialog closes.</returns>
    public static async Task ShowAsync(IDialogService dialogs, DocumentStoreDto store)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(store);
        var parameters = new DialogParameters<SearchIndexDialog> { { dialog => dialog.Store, store } };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<SearchIndexDialog>($"Search index of {store.Name}", parameters, options);
        await reference.Result;
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Credentials = [.. (await Api.GetCredentialsAsync(PageToken)).Where(credential => !credential.IsDatabase)];
        Index = await Api.GetSearchIndexAsync(Store.Id, PageToken);
        Credential = Index.Credential ?? Credentials.FirstOrDefault(credential => credential.IsLocal)?.Name;
        Model = Index.Model;
    }

    private void Close() => Dialog.Close();

    // Saves the settings when they changed (a new model starts the index over), then builds.
    private Task BuildAsync() => RunFormAsync(
        async () =>
        {
            Result = null;
            if (Index?.Credential != Credential?.Trim() || Index?.Model != Model?.Trim())
            {
                Index = await Api.SetSearchIndexAsync(Store.Id, new SearchIndexInputDto(Credential?.Trim(), Model?.Trim()), PageToken);
            }

            Building = true;
            try
            {
                Result = await Api.BuildSearchIndexAsync(Store.Id, PageToken);
                Index = Result.Index;
            }
            finally
            {
                Building = false;
            }
        },
        "credential",
        "model");

    private Task RemoveAsync() => RunAsync(async () =>
    {
        await Api.RemoveSearchIndexAsync(Store.Id, PageToken);
        Result = null;
        Index = await Api.GetSearchIndexAsync(Store.Id, PageToken);
        Model = null;
    });
}
