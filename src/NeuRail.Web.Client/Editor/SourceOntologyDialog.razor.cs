using System.Globalization;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Ontology button's dialog (R6.6): what NeuRail found out by itself about the table or file a widget reads, as one
/// circle with its details, their tags and why. It only shows: nothing here is saved, confirmed or peeked at.
/// </summary>
public sealed partial class SourceOntologyDialog : IDisposable
{
    private readonly CancellationTokenSource _closed = new();
    private readonly OntologyEditorModel _model = new();
    private readonly OntologyPicture _picture = new();
    private IReadOnlyList<SourceObjectDto> _objects = [];
    private string? _thing;
    private string? _problem;

    [Inject]
    private IOntologyApi Ontologies { get; set; } = default!;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    /// <summary>What the widget reads; <see langword="null"/> while it isn't set up.</summary>
    [Parameter]
    public SourceDescriptionRequestDto? Source { get; set; }

    private SourceObjectDto? Shown => _objects.FirstOrDefault(each => each.Thing == _thing) ?? _objects.FirstOrDefault();

    /// <summary>Shows what a widget reads.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="widget">The widget's name, for the title.</param>
    /// <param name="source">What it reads, or <see langword="null"/>.</param>
    /// <returns>A task that completes when the dialog is open.</returns>
    public static Task ShowAsync(IDialogService dialogs, string widget, SourceDescriptionRequestDto? source)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<SourceOntologyDialog> { { dialog => dialog.Source, source } };
        return dialogs.ShowAsync<SourceOntologyDialog>($"Ontology of {widget}", parameters, new DialogOptions { MaxWidth = MaxWidth.Large, FullWidth = true, CloseButton = true, CloseOnEscapeKey = true });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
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
            _model.Load(new OntologyDto(Guid.Empty, "Source", null, OntologyFormat.Yaml, opened.Document, null, null, default, default, null, 1));
            _picture.Update(_model);
            _objects = opened.Objects;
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

    private static IEnumerable<string> Lines(SourceChangeDto change)
    {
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

    private static string When(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private IEnumerable<DetailRow> Details(SourceObjectDto shown)
    {
        var document = _picture.Document!;
        return document.SlotNamesOf(shown.Thing).Select(name => Detail(document, shown, name)).OfType<DetailRow>();
    }

    private static DetailRow? Detail(OntologyDocument document, SourceObjectDto shown, string name)
    {
        if (document.SlotOf(shown.Thing, name) is not { } slot)
        {
            return null;
        }

        var column = slot.Annotation(OntologyAnnotations.Column) ?? name;
        var range = OntologyKinds.Of(document, slot);
        var kind = document.Classes.ContainsKey(range) ? $"Link to {range}" : OntologyKinds.Words(range);
        return new DetailRow(
            name,
            column,
            kind + (slot.Identifier == true ? ", the ID" : slot.Required == true ? ", required" : string.Empty),
            shown.Tags.TryGetValue(column, out var reason) ? reason == SensitivityHintReason.Name ? "its name" : "its values" : null);
    }

    private void Select(OntologySelection selection) => _thing = selection.Thing ?? _thing;

    // A circle can be moved to look at the rest; the picture isn't kept.
    private void Moved() => _picture.Update(_model);

    private sealed record DetailRow(string Name, string Column, string Kind, string? Why);
}
