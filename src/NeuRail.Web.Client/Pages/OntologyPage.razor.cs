using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Pages;

/// <summary>How the ontology page shows the ontology.</summary>
public enum OntologyView
{
    /// <summary>The Data Map only (Simple view).</summary>
    Map,

    /// <summary>The graph with its panel.</summary>
    Graph,

    /// <summary>The map above the text, both live.</summary>
    Both,

    /// <summary>The text only (Advanced view).</summary>
    Text,
}

/// <summary>
/// One ontology's editor (M11.2b): the text in YAML or JSON with problems underlined as the user types (the same Core
/// checks the server runs, layers 1–3, with the workspace's source names), the problems list, Compare with suggested
/// with Reset per thing or for all (Undo takes a reset back), Refresh suggestions, export and save over the version
/// opened. When workflows use the ontology, a warning names them before anything is saved. This is the Advanced view's
/// fallback: Monaco needs a CSP change (blob: workers and eval), which waits for the owner.
/// </summary>
public sealed partial class OntologyPage : IAsyncDisposable
{
    private OntologyGraphView? _graph;
    private IReadOnlyList<string>? _lit;
    private string? _checkedText;
    private bool _dataChecked;
    private OntologyLayout? _unsavedLayout;
    private CancellationTokenSource? _layoutPause;
    private IReadOnlyList<OntologyThingChanges> _changes = [];

    /// <summary>The ontology id from the address.</summary>
    [Parameter]
    public Guid Id { get; set; }

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private OntologyMapLaunch Launch { get; set; } = default!;

    /// <summary>The view from the address: <c>map</c>, <c>graph</c>, <c>text</c>, or map and text when absent.</summary>
    [SupplyParameterFromQuery(Name = "view")]
    public string? ViewName { get; set; }

    /// <summary>How long after the last move the graph's picture is saved.</summary>
    [Parameter]
    public TimeSpan LayoutPause { get; set; } = TimeSpan.FromSeconds(2);

    private OntologyPicture Picture { get; } = new();

    private OntologySelection Selection { get; set; } = OntologySelection.Whole;

    private OntologySampleReport? Report { get; set; }

    private OntologyView View { get; set; } = OntologyView.Both;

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

    private int Panel { get; set; }

    private IReadOnlyList<OntologyThingChanges> Changes => _changes;

    private bool IsDirty => Model.IsDirty || Ontology is not null
        && (!string.Equals(Name, Ontology.Name, StringComparison.Ordinal) || !string.Equals(Description, Ontology.Description ?? string.Empty, StringComparison.Ordinal));

    private string? NameError => ReferenceNames.IsValid(Name.Trim()) ? ProblemText("name") : ReferenceNames.Rule;

    private bool CanSave => !Busy && IsDirty && Model.Errors == 0 && ReferenceNames.IsValid(Name.Trim());

    private string SaveState => IsDirty
        ? Model.Errors > 0 ? "Unsaved; fix the errors to save" : "Unsaved changes"
        : $"Saved {ListPage.Updated(Ontology!.UpdatedAt)}";

    private string SaveStateClass => IsDirty ? "save-state dirty" : "save-state mud-text-secondary";

    private string ProblemsTitle => Model.Problems.Count == 0 ? "Problems" : string.Create(CultureInfo.InvariantCulture, $"Problems ({Model.Problems.Count})");

    private string ChangesSummary
    {
        get
        {
            var count = _changes.Sum(thing => thing.Changes.Count);
            return count == 1 ? "1 difference from the suggestions." : string.Create(CultureInfo.InvariantCulture, $"{count} differences from the suggestions.");
        }
    }

    private string SuggestedAt => Ontology?.SuggestedAt is { } at ? $" from {ListPage.Updated(at)}" : string.Empty;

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
        View = ViewName switch
        {
            "map" => OntologyView.Map,
            "graph" => OntologyView.Graph,
            "text" => OntologyView.Text,
            _ => OntologyView.Both,
        };
        (Launched, ReturnUrl) = Launch.Take(Id);
        Picture.Load(OntologyLayout.Read(ontology.Layout));
        Show(ontology);
        try
        {
            Assistants = [.. (await Api.GetAssistantsAsync(null, 1, 100, PageToken)).Items.Select(item => item.Name)];
        }
        catch (ApiException)
        {
            // Without assistants the map still works: the fixed grammar, and one card per store.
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
            Panel = 1;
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

    private Variant ViewVariant(OntologyView view) => View == view ? Variant.Filled : Variant.Outlined;

    private string ViewPressed(OntologyView view) => View == view ? "true" : "false";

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

    private static string KindClass(OntologyChangeKind kind) => kind.ToString().ToLowerInvariant();

    private static string KindLabel(OntologyChangeKind kind) => kind switch
    {
        OntologyChangeKind.Added => "Added",
        OntologyChangeKind.Changed => "Changed",
        _ => "Removed",
    };

    private string ExportUrl(OntologyFormat format) => $"api/v1/ontologies/{Id}/export?format={(format == OntologyFormat.Json ? "json" : "yaml")}";

    // The saved version's check (spec §5.5b): SARIF 2.1.0 for review tools, or plain JSON.
    private string CheckReportUrl(string format) => $"api/v1/ontologies/{Id}/check-report?format={format}";

    private Variant FormatVariant(OntologyFormat format) => Model.Format == format ? Variant.Filled : Variant.Outlined;

    private string Pressed(OntologyFormat format) => Model.Format == format ? "true" : "false";

    private void Show(OntologyDto ontology)
    {
        Ontology = ontology;
        Name = ontology.Name;
        Description = ontology.Description ?? string.Empty;
        Model.Load(ontology);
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

    private void OnChecked()
    {
        _changes = Model.Changes();
        Picture.Update(Model);
        if (Picture.Document is { } document && !Selection.IsIn(document))
        {
            Selection = OntologySelection.Whole;
        }

        if (_checkedText != Model.Text)
        {
            // What was measured was measured with another text.
            Report = null;
        }
    }

    private void OnDataChecked(OntologySampleReport? report) => (Report, _checkedText, _dataChecked) = (report, Model.Text, true);

    private Task LocateAsync(OntologySelection selection) => _graph?.FlyToAsync(selection) ?? Task.CompletedTask;

    private void Compare() => (View, Panel) = (OntologyView.Both, 1);

    // The picture is no edit of the ontology: it saves itself once the moving stops, and says nothing.
    private async Task OnLayoutChanged(OntologyLayout layout)
    {
        _unsavedLayout = layout;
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
        if (_unsavedLayout is not { } layout)
        {
            return;
        }

        try
        {
            await Ontologies.SaveOntologyLayoutAsync(Id, new OntologyLayoutDto(layout.Write()), CancellationToken.None);
            if (ReferenceEquals(_unsavedLayout, layout))
            {
                _unsavedLayout = null;
            }
        }
        catch (ApiException)
        {
            // It stays unsaved, and the next move tries again.
        }
    }

    private void SwitchTo(OntologyFormat format)
    {
        Error = Model.SwitchTo(format) ? null : "Fix the errors first: the text has to read before it can be shown in another format.";
        OnChecked();
    }

    private void ResetThing(string thing)
    {
        Model.Reset(OntologyScope.ForThing(thing));
        OnChecked();
    }

    private void ResetAll()
    {
        Model.Reset(OntologyScope.Whole);
        OnChecked();
    }

    private void Undo()
    {
        Model.Undo();
        OnChecked();
    }

    private async Task DiscardAsync()
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Discard changes",
            Message = "Go back to the ontology as last saved? Your changes since then are lost.",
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
            Show(await Ontologies.UpdateOntologyAsync(Id, input, PageToken));
        }
        catch (ApiException exception) when (exception.Errors.ContainsKey("name"))
        {
            Problems = exception.Errors.Where(problem => problem.Key == "name").ToDictionary();
        }
    });

    private async Task RefreshSuggestionsAsync()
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

        Panel = 1;
    }
}
