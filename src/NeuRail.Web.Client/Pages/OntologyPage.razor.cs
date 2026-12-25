using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// One ontology's editor (DEC-125): the graph, the panel beside it with the text and the problems (the same Core checks the
/// server runs, layers 1 to 3, as the user types), and the bar to type changes and try a question. Undo and Redo walk every
/// change; Save goes over the version opened. When workflows use the ontology, a warning names them before anything is saved.
/// </summary>
public sealed partial class OntologyPage : IAsyncDisposable
{
    private OntologyGraphView? _graph;
    private CheckedOnData? _checked;
    private bool _reportHolds;
    private bool _dataChecked;
    private bool _wide;
    private OntologySelection? _drawn;
    private OntologySelection _selection = OntologySelection.Whole;
    private OntologyLayout? _settled;
    private bool _layoutUnsaved;
    private CancellationTokenSource? _layoutPause;

    /// <summary>The ontology id from the address.</summary>
    [Parameter]
    public Guid Id { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [Inject]
    private OntologyMapLaunch Launch { get; set; } = default!;

    /// <summary>The view from the address: <c>text</c> opens the panel wide on its text; anything else opens the graph.</summary>
    [SupplyParameterFromQuery(Name = "view")]
    public string? ViewName { get; set; }

    /// <summary>How long after the last move the graph's picture is saved.</summary>
    [Parameter]
    public TimeSpan LayoutPause { get; set; } = TimeSpan.FromSeconds(2);

    private OntologyPicture Picture { get; } = new();

    private OntologySelection Selection
    {
        get => _selection;
        set
        {
            _selection = value;
            _drawn = _drawn == value ? value : null;
        }
    }

    private OntologySampleReport? Report { get; set; }

    private IReadOnlyList<string> Assistants { get; set; } = [];

    private string? Helper { get; set; }

    private string? ReturnUrl { get; set; }

    private bool Drafting { get; set; }

    private IReadOnlyList<OntologySourceDto> Launched { get; set; } = [];

    private string SourcesText => string.Join(", ", Launched.Select(source => source.Path is null ? ThingLook.SourceName(source.Name) : $"{ThingLook.SourceName(source.Name)}/{source.Path}"));

    /// <summary>The editor's state; public for tests.</summary>
    internal OntologyEditorModel Model { get; } = new();

    private OntologyDto? Ontology { get; set; }

    private IReadOnlyList<string> Workflows { get; set; } = [];

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private bool IsDirty => Model.IsDirty || Ontology is not null
        && (!string.Equals(Name, Ontology.Name, StringComparison.Ordinal) || !string.Equals(Description, Ontology.Description ?? string.Empty, StringComparison.Ordinal));

    private bool CanSave => !Busy && IsDirty && Model.Errors == 0 && ReferenceNames.IsValid(Name.Trim());

    private string SaveState => IsDirty
        ? Model.Errors > 0 ? "Unsaved; fix the errors to save" : "Unsaved changes"
        : $"Saved {ListPage.Updated(Ontology!.UpdatedAt)}";

    private string SaveStateClass => IsDirty ? "save-state dirty" : "save-state mud-text-secondary";

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        var ontology = await Ontologies.GetOntologyAsync(Id, PageToken);
        var usage = await Ontologies.GetOntologyUsageAsync(Id, PageToken);
        var credentials = await Api.GetCredentialsAsync(PageToken);
        var stores = await Api.GetDocumentStoresAsync(null, 1, 100, PageToken);
        Model.Sources = new HashSet<string>(
            [.. credentials.Where(credential => credential.IsDatabase).Select(credential => credential.Name),
             .. stores.Items.Select(store => ReferenceSyntax.Store.Reference(store.Name))],
            StringComparer.OrdinalIgnoreCase);
        Workflows = usage.Workflows;
        _wide = ViewName == "text";
        (Launched, ReturnUrl) = Launch.Take(Id);
        Show(ontology);
        try
        {
            Assistants = [.. (await Api.GetAssistantsAsync(null, 1, 100, PageToken)).Items.Select(item => item.Name)];
        }
        catch (ApiException)
        {
            // Without assistants the map still works: the fixed grammar, and one thing per store.
        }

        await DraftLaunchedAsync();
    }

    // Opened from a Data Map with sources linked: draft the ones the suggestions don't cover yet, so drafts appear on
    // their own. An empty ontology takes the draft as its document (the server does that).
    private async Task DraftLaunchedAsync()
    {
        var covered = Model.Suggested?.Classes.Values.Select(thing => thing.Annotation(OntologyAnnotations.Source)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var known = Model.Document?.Classes.Values.Select(thing => thing.Annotation(OntologyAnnotations.Source)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var missing = Launched.Where(source => !covered.Contains(source.Name) && !known.Contains(source.Name)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        Drafting = true;
        StateHasChanged();
        try
        {
            var refreshed = await Ontologies.RefreshOntologySuggestionsAsync(Id, new OntologyRefreshDto([.. Launched], Helper), PageToken);
            Show(refreshed);
            SayWhatIsNew();
        }
        catch (ApiException exception)
        {
            Error = MessageFor(exception);
        }
        finally
        {
            Drafting = false;
        }
    }

    /// <inheritdoc />
    protected override string MessageFor(ApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Status switch
        {
            409 => "Someone saved a newer version while you were editing. Copy your changes, open the ontology again and add them back.",
            _ => exception.Explanation,
        };
    }

    private string ExportUrl(OntologyFormat format) => $"api/v1/ontologies/{Id}/export?format={(format == OntologyFormat.Json ? "json" : "yaml")}";

    // The saved version's check (spec §5.5b): SARIF 2.1.0 for review tools, or plain JSON.
    private string CheckReportUrl(string format) => $"api/v1/ontologies/{Id}/check-report?format={format}";

    private void Show(OntologyDto ontology)
    {
        Ontology = ontology;
        Name = ontology.Name;
        Description = ontology.Description ?? string.Empty;
        Model.Load(ontology);
        _settled = Model.Layout;
        OnChecked();
    }

    /// <summary>Saves a picture that waits for its pause, then cancels the page's calls.</summary>
    /// <returns>A task that completes when the picture is saved.</returns>
    public async ValueTask DisposeAsync()
    {
        Dispose();
        _layoutPause?.Cancel();
        await SaveLayoutAsync();
    }

    // After every change, with what it selects, if anything.
    private void OnChecked(OntologySelection? select = null)
    {
        var moved = !ReferenceEquals(Model.Layout, _settled);
        KeepWhatHolds();
        Picture.Update(Model, Report, _proposals);
        _settled = Model.Layout;
        _focus = _focus is { } focused && Picture.Document?.Classes.ContainsKey(focused) == true ? focused : null;
        if (Picture.Document is { } document)
        {
            var wanted = select ?? Selection;
            var next = wanted.IsIn(document) ? wanted : OntologySelection.Whole;
            if (next != Selection)
            {
                Selection = next;
            }
        }

        if (moved)
        {
            _ = SaveLayoutSoonAsync();
        }
    }

    // What was measured stays for the visit, as long as it was measured on the same columns.
    private void KeepWhatHolds()
    {
        if (Model.Document is { } document)
        {
            Report = _checked?.For(document);
            _reportHolds = _checked?.StillHolds(document) == true;
        }
    }

    private void OnDataChecked(OntologySampleReport? report)
    {
        _checked = report is null || Model.Document is not { } document ? null : new CheckedOnData(report, document);
        _dataChecked = true;
        KeepWhatHolds();
        Picture.Update(Model, Report, _proposals);
        _settled = Model.Layout;
    }

    private Task LocateAsync(OntologySelection selection) => _graph?.FlyToAsync(selection) ?? Task.CompletedTask;

    // The picture is no edit of the ontology: it saves itself once the moving stops, and says nothing.
    private async Task SaveLayoutSoonAsync()
    {
        _layoutUnsaved = true;
        _layoutPause?.Cancel();
        _layoutPause = new CancellationTokenSource();
        try
        {
            await Task.Delay(LayoutPause, _layoutPause.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        await SaveLayoutAsync();
    }

    private async Task SaveLayoutAsync()
    {
        if (!_layoutUnsaved)
        {
            return;
        }

        _layoutUnsaved = false;
        try
        {
            await Ontologies.SaveOntologyLayoutAsync(Id, new OntologyLayoutDto(Picture.Kept().Write()), CancellationToken.None);
        }
        catch (ApiException)
        {
            // It stays unsaved, and the next move tries again.
            _layoutUnsaved = true;
        }
    }

    private void Undo()
    {
        if (!Busy && Model.CanUndo)
        {
            Model.Undo();
            OnChecked();
        }
    }

    private void Redo()
    {
        if (!Busy && Model.CanRedo)
        {
            Model.Redo();
            OnChecked();
        }
    }

    private Task<string?> RenameAsync(string name)
    {
        if (!ReferenceNames.IsValid(name.Trim()))
        {
            return Task.FromResult<string?>(ReferenceNames.Rule);
        }

        Name = name.Trim();
        StateHasChanged();
        return Task.FromResult<string?>(null);
    }

    private async Task DiscardAsync()
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Discard changes",
            Message = "Go back to the ontology as last saved? Undo brings the things back, but not its name and description.",
            YesText = "Discard",
            CancelText = "Keep editing",
        });
        if (answer == true)
        {
            Name = Ontology!.Name;
            Description = Ontology.Description ?? string.Empty;
            Model.Discard();
            OnChecked();
        }
    }

    private Task SaveAsync() => RunAsync(async () =>
    {
        ClearProblems();
        var description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        var input = new OntologyInputDto(Name.Trim(), description, Model.Format, Model.Text, Ontology!.Version, Reset: Model.LastReset);
        try
        {
            var saved = await Ontologies.UpdateOntologyAsync(Id, input, PageToken);
            (Ontology, Name, Description) = (saved, saved.Name, saved.Description ?? string.Empty);
            Model.Saved(saved);
            OnChecked();
        }
        catch (ApiException exception) when (exception.Errors.ContainsKey("name") || exception.Errors.ContainsKey("reason"))
        {
            Error = exception.Explanation;
        }
    });

    private async Task ReadSourcesAsync()
    {
        if (await OntologyRefreshDialog.ShowAsync(Dialogs, Id, Helper) is not { } refreshed)
        {
            return;
        }

        // A draft replaces only an empty ontology, on the server; unsaved edits stay, with the new suggestions beside them.
        if (IsDirty)
        {
            Ontology = refreshed;
            Model.UseSuggested(refreshed);
            OnChecked();
        }
        else
        {
            Show(refreshed);
        }

        SayWhatIsNew();
    }

    // Tables that aren't on the graph are found under Add thing, so say so when there are any.
    private void SayWhatIsNew()
    {
        if (Model.Document is { } document && Model.Suggested is { } suggested && OntologyGraph.NotOnTheMap(document, suggested).Count is var found and > 0)
        {
            Snackbar.Add($"NeuRail found {OntologyGraph.Count(found, "thing")} that {(found == 1 ? "isn't" : "aren't")} on the map. Add thing lists {(found == 1 ? "it" : "them")}.", Severity.Info);
        }
    }
}
