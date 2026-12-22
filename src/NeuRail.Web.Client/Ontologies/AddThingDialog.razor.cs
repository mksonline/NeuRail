using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>What someone picked in <see cref="AddThingDialog"/>.</summary>
/// <param name="Things">The things to add, by the names NeuRail drafted.</param>
/// <param name="AddSource">Whether they want to add a source instead.</param>
public sealed record AddThingChoice(IReadOnlyList<string> Things, bool AddSource);

/// <summary>The tables and files NeuRail found that aren't on the map, by source.</summary>
public sealed partial class AddThingDialog
{
    // A source can have hundreds of tables; the filter finds the rest.
    private const int MaxShown = 100;

    private readonly HashSet<string> _chosen = new(StringComparer.Ordinal);
    private string? _text;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    /// <summary>What NeuRail drafted.</summary>
    [Parameter]
    public OntologyDocument? Suggested { get; set; }

    /// <summary>The source to show; <see langword="null"/> for all.</summary>
    [Parameter]
    public string? Source { get; set; }

    private IReadOnlyList<IGrouping<string, string>> Groups { get; set; } = [];

    /// <summary>Opens the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="document">The ontology.</param>
    /// <param name="suggested">What NeuRail drafted.</param>
    /// <param name="source">The source to show; <see langword="null"/> for all.</param>
    /// <returns>What was picked, or <see langword="null"/> when it was cancelled.</returns>
    public static async Task<AddThingChoice?> ShowAsync(IDialogService dialogs, OntologyDocument document, OntologyDocument? suggested, string? source)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<AddThingDialog> { { dialog => dialog.Document, document }, { dialog => dialog.Suggested, suggested }, { dialog => dialog.Source, source } };
        var shown = await dialogs.ShowAsync<AddThingDialog>("Add things from a table or file", parameters, new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true });
        return await shown.Result is { Canceled: false, Data: AddThingChoice choice } ? choice : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized() => Groups = Suggested is null
        ? []
        : [.. OntologyGraph.NotOnTheMap(Document, Suggested)
            .GroupBy(name => Suggested.Classes[name].Annotation(OntologyAnnotations.Source) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(group => Source is null || string.Equals(group.Key, Source, StringComparison.OrdinalIgnoreCase))];

    private string? TableOf(string name) => Suggested!.Classes[name].Annotation(OntologyAnnotations.Table);

    private bool IsShown(string name) => string.IsNullOrWhiteSpace(_text)
        || name.Contains(_text.Trim(), StringComparison.OrdinalIgnoreCase) || TableOf(name)?.Contains(_text.Trim(), StringComparison.OrdinalIgnoreCase) == true;

    private void Choose(string name, bool chosen)
    {
        if (chosen)
        {
            _chosen.Add(name);
        }
        else
        {
            _chosen.Remove(name);
        }
    }

    private void Add() => Dialog.Close(DialogResult.Ok(new AddThingChoice([.. _chosen], false)));
}
