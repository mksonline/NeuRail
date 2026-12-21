using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Picks the sources to draft suggestions from: database credentials, and CSV, TSV or Excel files in document stores.
/// The server reads their structure only and stores the result as the ontology's suggested baseline.
/// </summary>
public sealed partial class OntologyRefreshDialog : ApiPageBase
{
    /// <summary>The most sources one refresh reads, as the server allows.</summary>
    public const int MaxSources = 10;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    /// <summary>The helper model's assistant, which drafts what a store's documents are about; none for cards by hand.</summary>
    [Parameter]
    public string? Assistant { get; set; }

    /// <summary>The ontology to refresh.</summary>
    [Parameter]
    public Guid OntologyId { get; set; }

    private List<Choice> Databases { get; } = [];

    private List<Choice> Stores { get; } = [];

    private int SelectedCount => Databases.Count(choice => choice.Selected) + Stores.Count(choice => choice.Selected);

    private bool CanRefresh => !Busy && SelectedCount is > 0 and <= MaxSources && Stores.All(choice => !choice.Selected || !string.IsNullOrWhiteSpace(choice.Path));

    /// <summary>Shows the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="id">The ontology to refresh.</param>
    /// <param name="assistant">The helper model's assistant, if one is chosen.</param>
    /// <returns>The ontology with its new suggestions, or <see langword="null"/> when cancelled.</returns>
    public static async Task<OntologyDto?> ShowAsync(IDialogService dialogs, Guid id, string? assistant = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<OntologyRefreshDialog> { { dialog => dialog.OntologyId, id }, { dialog => dialog.Assistant, assistant } };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<OntologyRefreshDialog>("Refresh suggestions", parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: OntologyDto refreshed } ? refreshed : null;
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        var credentials = await Api.GetCredentialsAsync(PageToken);
        var stores = await Api.GetDocumentStoresAsync(null, 1, 100, PageToken);
        Databases.Clear();
        Databases.AddRange(credentials.Where(credential => credential.IsDatabase).Select(credential => new Choice(credential.Name)));
        Stores.Clear();
        Stores.AddRange(stores.Items.Select(store => new Choice(store.Name)));
    }

    private void Cancel() => Dialog.Cancel();

    private Task RefreshAsync() => RunFormAsync(
        async () =>
        {
            IReadOnlyList<OntologySourceDto> sources =
            [
                .. Databases.Where(choice => choice.Selected).Select(choice => new OntologySourceDto(choice.Name)),
                .. Stores.Where(choice => choice.Selected).Select(choice => new OntologySourceDto(ReferenceSyntax.Store.Reference(choice.Name), choice.Path.Trim().Length == 0 ? null : choice.Path.Trim())),
            ];
            var refreshed = await Ontologies.RefreshOntologySuggestionsAsync(OntologyId, new OntologyRefreshDto(sources, Assistant), PageToken);
            Dialog.Close(DialogResult.Ok(refreshed));
        });

    private sealed class Choice(string name)
    {
        public string Name { get; } = name;

        public bool Selected { get; set; }

        public string Path { get; set; } = string.Empty;
    }
}
