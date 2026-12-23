using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A column to make a thing from.</summary>
/// <param name="Thing">The thing whose column it is.</param>
/// <param name="Detail">The detail that reads it.</param>
/// <param name="Name">What to call the new thing; <see langword="null"/> after the detail.</param>
/// <param name="Confidential">Whether its values are masked.</param>
public sealed record ColumnThingChoice(string Thing, string Detail, string? Name, bool Confidential);

/// <summary>Picks the column whose different values become a thing.</summary>
public sealed partial class ColumnThingDialog
{
    private string _picked = string.Empty;
    private string? _name;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    /// <summary>The ontology.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyDocument Document { get; set; } = default!;

    private IReadOnlyList<ColumnThingChoice> Choices { get; set; } = [];

    private ColumnThingChoice? Picked => Choices.FirstOrDefault(choice => KeyOf(choice) == _picked);

    /// <summary>Opens the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="document">The ontology.</param>
    /// <returns>The choice, or <see langword="null"/> when it was cancelled.</returns>
    public static async Task<ColumnThingChoice?> ShowAsync(IDialogService dialogs, OntologyDocument document)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<ColumnThingDialog> { { dialog => dialog.Document, document } };
        var shown = await dialogs.ShowAsync<ColumnThingDialog>("Add a thing from a column", parameters, new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true });
        return await shown.Result is { Canceled: false, Data: ColumnThingChoice choice } ? choice : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized() => Choices =
    [
        .. Document.Classes.Keys.Where(thing => Document.ValuesOf(thing) is null).SelectMany(thing => Document.SlotNamesOf(thing)
            .Where(detail => OntologyMapEdits.WhyNotAThing(Document, thing, detail) is null)
            .Select(detail => new ColumnThingChoice(thing, detail, null, ThingLook.IsConfidential(detail, Document.SlotOf(thing, detail)!)))),
    ];

    private static string KeyOf(ColumnThingChoice choice) => $"{choice.Thing}.{choice.Detail}";

    private Task<string?> PickAsync(string key)
    {
        _picked = key;
        StateHasChanged();
        return Task.FromResult<string?>(null);
    }

    private void Add() => Dialog.Close(DialogResult.Ok(Picked! with { Name = string.IsNullOrWhiteSpace(_name) ? null : OntologyMapEdits.NameFrom(_name) }));
}
