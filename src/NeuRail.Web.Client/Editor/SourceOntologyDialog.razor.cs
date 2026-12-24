using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Ontology button's dialog (R6.6, R6.8, R6.10): what is known of the table or file a widget reads, as one document that
/// the graph, the panel and the text show. A person names, describes, confirms and tags in it; a save keeps only what
/// differs from what NeuRail finds. When the source changed since someone last looked, it says what, until someone saves or
/// keeps it as it is.
/// </summary>
public sealed partial class SourceOntologyDialog : IDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private readonly OntologyEditorModel _model = new() { IsSource = true };
    private readonly OntologyPicture _picture = new();
    private OntologyGraphView? _graph;
    private OntologySelection _selection = OntologySelection.Whole;
    private SourceDescriptionsDto? _opened;
    private string? _problem;
    private string? _saveProblem;
    private bool _busy;
    private bool _asksToClose;
    private bool _wasDirty;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    /// <summary>What the widget reads; <see langword="null"/> while it isn't set up.</summary>
    [Parameter]
    public SourceDescriptionRequestDto? Source { get; set; }

    // The table of what is selected; a thing's name can be edited, where it lives can't.
    private SourceObjectDto? Shown =>
        _selection.Thing is { } thing && _picture.Document?.Classes.Find(thing)?.Annotation(OntologyAnnotations.Table) is { } table
            ? _opened!.Objects.FirstOrDefault(each => each.Name == table)
            : _opened!.Objects is [var only] ? only : null;

    private bool IsDue => _opened!.Objects.Any(each => each.Moved || each.Marks is { Count: > 0 });

    private IReadOnlyList<string> Changes =>
        [.. _opened!.Objects.SelectMany(each => Lines(each).Select(line => _opened.Objects.Count == 1 ? line : $"{each.Name}: {line}"))];

    private string State => !_model.IsDirty ? string.Empty : _model.Errors > 0 ? "Unsaved; fix the errors to save" : "Unsaved changes";

    // A click beside it never closes it, and Escape only while everything is saved; Close asks otherwise.
    private static DialogOptions Options => new() { MaxWidth = MaxWidth.ExtraLarge, FullWidth = true, BackdropClick = false, CloseOnEscapeKey = true };

    /// <summary>Shows what a widget reads.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="widget">The widget's name, for the title.</param>
    /// <param name="source">What it reads, or <see langword="null"/>.</param>
    /// <returns>A task that completes when the dialog is open.</returns>
    public static Task ShowAsync(IDialogService dialogs, string widget, SourceDescriptionRequestDto? source)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<SourceOntologyDialog> { { dialog => dialog.Source, source } };

        return dialogs.ShowAsync<SourceOntologyDialog>($"Ontology of {widget}", parameters, Options);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_model.IsDirty != _wasDirty)
        {
            _wasDirty = _model.IsDirty;
            await Dialog.SetOptionsAsync(Options with { CloseOnEscapeKey = !_wasDirty });
        }
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        if (Source is null)
        {
            _problem = "This widget doesn't say yet what it reads. Pick a database and a table or a SELECT, or a store and a CSV or Excel file, then press Ontology again.";
            return;
        }

        try
        {
            var opened = await Ontologies.DescribeSourceAsync(Source, _closed.Token);
            _model.Load(ToOntology(opened));
            _opened = opened;
            _picture.Update(_model);
            _selection = opened.Objects is [var first, ..] ? OntologySelection.OfThing(first.Thing) : OntologySelection.Whole;
        }
        catch (ApiException exception)
        {
            _problem = exception.Status == 404
                ? "This workspace doesn't have this database or store. Pick another one in the widget."
                : exception.Explanation;
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
            // The dialog was closed before the answer came.
        }
    }

    private static IEnumerable<string> Lines(SourceObjectDto shown)
    {
        if (shown.Moved)
        {
            yield return "It is read from another server, database or folder than when this was last saved";
        }

        foreach (var mark in shown.Marks ?? [])
        {
            yield return mark.IsGone ? $"{mark.Column}, which you edited, is gone" : $"{mark.Column}, which you edited, was {mark.Was} and is {mark.Now}";
        }

        if (shown.Change is not { } change)
        {
            yield break;
        }

        if (change.Added.Count + change.Removed.Count + change.Changed.Count == 0)
        {
            yield return "The same columns, in another order";
        }

        if (change.Added.Count > 0)
        {
            yield return $"New: {string.Join(", ", change.Added)}";
        }

        if (change.Removed.Count > 0)
        {
            yield return $"Gone: {string.Join(", ", change.Removed)}";
        }

        if (change.Changed.Count > 0)
        {
            yield return $"Another kind or rule: {string.Join(", ", change.Changed)}";
        }
    }

    private static string Tagged(SourceObjectDto shown) =>
        $"NeuRail tagged {string.Join(", ", shown.Tags.Select(tag => $"{tag.Key} (its {(tag.Value == SensitivityHintReason.Name ? "name" : "values")})"))}.";

    private static string When(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    // In the format someone is reading.
    private OntologyDto ToOntology(SourceDescriptionsDto opened) => new(
        Guid.Empty,
        "Source",
        null,
        _model.Format,
        _model.Format == OntologyFormat.Yaml ? opened.Document : OntologySerializer.Write(OntologySerializer.Read(opened.Document, OntologyFormat.Yaml).Document!, _model.Format),
        opened.Generated,
        null,
        default,
        default,
        null,
        1,
        _model.Layout.Write());

    // After every change, with what it selects, if anything.
    private void OnChanged(OntologySelection? select = null)
    {
        _picture.Update(_model);
        var wanted = select ?? _selection;
        _selection = _picture.Document is { } document && !wanted.IsIn(document) ? OntologySelection.Whole : wanted;
    }

    private Task LocateAsync(OntologySelection selection) => _graph?.FlyToAsync(selection) ?? Task.CompletedTask;

    private void Undo()
    {
        _model.Undo();
        OnChanged();
    }

    private void Redo()
    {
        _model.Redo();
        OnChanged();
    }

    private async Task SaveAsync()
    {
        (_busy, _saveProblem) = (true, null);
        try
        {
            var objects = _opened!.Objects;
            var saved = await Ontologies.SaveSourceAsync(
                new SourceDocumentInputDto(objects[0].Source, _model.Text, _model.Format, [.. objects.Select(each => new OpenedObjectDto(each.Name, each.Version, each.Described))]), _closed.Token);
            _model.Saved(ToOntology(saved));
            _opened = saved with { More = _opened.More };
            OnChanged();
            Snackbar.Add("Saved. The next run uses it.", Severity.Success);
        }
        catch (ApiException exception)
        {
            _saveProblem = exception.Status == 409
                ? "Someone saved this, or the source changed, while you were editing. Copy your changes from YAML / JSON, close this, press Ontology again and add them back."
                : exception.Explanation;
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested)
        {
            // The dialog was closed before the answer came.
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task CloseAsync()
    {
        if (_asksToClose)
        {
            return;
        }

        _asksToClose = true;
        var leaves = !_model.IsDirty || await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Close without saving?",
            Message = "What you changed here isn't saved.",
            YesText = "Close",
            CancelText = "Keep editing",
        }) == true;
        _asksToClose = false;
        if (leaves)
        {
            Dialog.Close();
        }
    }
}
