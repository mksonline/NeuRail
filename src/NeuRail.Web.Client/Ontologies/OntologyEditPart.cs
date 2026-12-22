using Microsoft.AspNetCore.Components;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// A part of the ontology page that edits: the graph, the panel and what is in it. Each edit is a pure function applied
/// through the editor's model, so the graph, the panel and the text always show the same document and Undo takes it back.
/// </summary>
public abstract class OntologyEditPart : ComponentBase
{
    /// <summary>The editor's state.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyEditorModel Model { get; set; } = default!;

    /// <summary>Raised after an edit, with what to select now; <see langword="null"/> to keep the selection.</summary>
    [Parameter]
    public EventCallback<OntologySelection?> Changed { get; set; }

    /// <summary>Whether the page is busy.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Asks before something with consequences.</summary>
    [Inject]
    protected IDialogService Dialogs { get; set; } = default!;

    /// <summary>Says what happened, with Undo.</summary>
    [Inject]
    protected ISnackbar Snackbar { get; set; } = default!;

    /// <summary>Why the last edit wasn't made, as a sentence.</summary>
    protected string? Problem { get; private set; }

    /// <inheritdoc />
    protected override void OnParametersSet() => Problem = null;

    /// <summary>Makes an edit, as one step.</summary>
    /// <param name="edit">The edit.</param>
    /// <param name="what">What it does, such as "Rename Employee to Person".</param>
    /// <param name="select">What to select then, asked after the edit; <see langword="null"/> to keep the selection.</param>
    /// <param name="place">What the step does to the picture.</param>
    /// <returns>Why it wasn't made, or <see langword="null"/>.</returns>
    protected async Task<string?> EditAsync(Func<OntologyDocument, OntologyDocument> edit, string what, Func<OntologySelection?>? select = null, Func<OntologyLayout, OntologyLayout>? place = null)
    {
        Problem = null;
        try
        {
            if (Model.Apply(edit, what, place))
            {
                await Changed.InvokeAsync(select?.Invoke());
            }
        }
        catch (ArgumentException exception)
        {
            // The parameter's name, which .NET adds to the message, says nothing to a person.
            Problem = exception.ParamName is { } name ? exception.Message.Replace($" (Parameter '{name}')", string.Empty, StringComparison.Ordinal) : exception.Message;
        }

        return Problem;
    }

    /// <summary>Makes a thing from a detail's column, as one step, and selects it.</summary>
    /// <param name="thing">The thing that has the detail.</param>
    /// <param name="detail">The detail.</param>
    /// <param name="place">Where the new thing goes, by its name; <see langword="null"/> for a free place.</param>
    /// <returns>Why it wasn't made, or <see langword="null"/>.</returns>
    protected Task<string?> MakeThingAsync(string thing, string detail, Func<OntologyLayout, string, OntologyLayout>? place = null)
    {
        var made = string.Empty;
        return EditAsync(
            document =>
            {
                (document, made, _) = OntologyMapEdits.AddColumnThing(document, thing, detail);
                return document;
            },
            $"Make {thing}'s {detail} a thing",
            () => OntologySelection.OfThing(made),
            place is null ? null : layout => place(layout, made));
    }

    /// <summary>Removes a thing or a link. It asks first when something else goes with it, and offers Undo for six seconds.</summary>
    /// <param name="selection">What to remove.</param>
    /// <returns>A task that completes when it is gone, or was kept.</returns>
    protected async Task RemoveAsync(OntologySelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (Model.Document is not { } document || !selection.IsIn(document))
        {
            return;
        }

        if (selection.Kind == OntologySelectionKind.Link)
        {
            if (await EditAsync(now => OntologyMapEdits.RemoveDetail(now, selection.Thing!, selection.Link!), $"Remove {selection.Thing}'s link {OntologyNames.Words(selection.Link!)}", () => OntologySelection.OfThing(selection.Thing!)) is null)
            {
                SayWithUndo($"Removed {selection.Thing}'s link {OntologyNames.Words(selection.Link!)}.", selection);
            }
        }
        else if (selection.Kind == OntologySelectionKind.Thing)
        {
            if (WhatGoesWith(document, selection.Thing!) is { } consequences && await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
            {
                Title = $"Remove {selection.Thing}?",
                Message = $"{consequences} The data itself isn't touched.",
                YesText = "Remove",
                CancelText = "Keep it",
            }) != true)
            {
                return;
            }

            if (await EditAsync(now => OntologyMapEdits.RemoveThing(now, selection.Thing!), $"Remove {selection.Thing}", () => OntologySelection.Whole) is null)
            {
                SayWithUndo($"Removed {selection.Thing}. Its data isn't touched.", selection);
            }
        }
    }

    /// <summary>Says what just happened, with Undo for six seconds.</summary>
    /// <param name="message">What happened.</param>
    /// <param name="back">What to select when it is undone.</param>
    protected void SayWithUndo(string message, OntologySelection? back)
    {
        var (model, step, changed, snackbar) = (Model, Model.LastStep, Changed, Snackbar);
        Snackbar.Add(message, Severity.Normal, options =>
        {
            options.VisibleStateDuration = 6000;
            options.Action = "Undo";
            options.OnClick = async _ =>
            {
                // Only this step: after another edit, Undo would take that one back.
                if (ReferenceEquals(model.LastStep, step))
                {
                    model.Undo();
                    await changed.InvokeAsync(back);
                }
                else
                {
                    snackbar.Add("Something else changed since then. Undo above the graph takes the steps back one by one.", Severity.Info);
                }
            };
        });
    }

    private static string? WhatGoesWith(OntologyDocument document, string thing)
    {
        var made = OntologyMapEdits.MadeFrom(document, thing);
        var links = OntologyMapEdits.Links(document).Where(link => link.Target == thing && link.Thing != thing && !made.Contains(link.Thing))
            .ToLookup(link => OntologyMapEdits.MatchColumn(document, link.Thing, link.Name) is not null);
        var (plain, unmatched) = (links[true].Count(), links[false].Count());
        var parts = new[]
        {
            made.Count == 0 ? null : $"{string.Join(" and ", made)} {(made.Count == 1 ? "is" : "are")} made from its columns and {(made.Count == 1 ? "goes" : "go")} with it.",
            plain == 0 ? null : $"{OntologyGraph.Count(plain, "link")} to it {(plain == 1 ? "becomes a plain detail" : "become plain details")}.",
            unmatched == 0 ? null : $"{OntologyGraph.Count(unmatched, "link")} to it {(unmatched == 1 ? "is matched on nothing and goes" : "are matched on nothing and go")} with it.",
        }.OfType<string>().ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }
}
