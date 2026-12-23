using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Ontologies;

/// <content>What the graph edits by itself: adding things, drawing links, confirming, renaming in place, removing, and tidying up.</content>
public sealed partial class OntologyGraphView
{
    private ElementReference _rename;
    private AddMenu? _menu;
    private string? _renaming;
    private string _newName = string.Empty;
    private bool _startsRename;

    // The circle that takes the focus back from the field on it.
    private string? _refocus;

    private bool CantEdit => ReadOnly || Disabled || Model.Document is null;

    /// <summary>A line was drawn from a circle to a circle.</summary>
    /// <param name="from">The thing it was drawn from.</param>
    /// <param name="to">The thing it was dropped on.</param>
    /// <returns>A task that completes when the link is there, or was refused.</returns>
    [JSInvokable]
    public Task LinkDrawn(string from, string to) => InvokeAsync(async () =>
    {
        if (CantEdit || Model.Document is not { } document || from is null || to is null || !document.Classes.ContainsKey(from) || !document.Classes.ContainsKey(to))
        {
            return;
        }

        // The arrow leaves the thing that holds the value, whichever way it was drawn.
        var (item, owner) = (from, to);
        if (from != to && (document.ValuesOf(from) is not null || (OntologyMapEdits.GuessMatch(document, from, to) is null && OntologyMapEdits.GuessMatch(document, to, from) is not null)))
        {
            (item, owner) = (to, from);
        }

        string? link = null;
        var problem = await EditAsync(
            now =>
            {
                (now, link) = OntologyMapEdits.AddLink(now, item, owner, LinkCardinality.One, null);
                return now;
            },
            $"Link {item} to {owner}",
            () =>
            {
                var drawn = OntologySelection.OfLink(item, link!);
                LinkAdded?.Invoke(drawn);
                return drawn;
            });
        if (problem is not null)
        {
            Snackbar.Add(problem, Severity.Warning);
        }
        else if (item != from)
        {
            Snackbar.Add($"Drawn the other way round: {item} holds the value that says which {owner}.", Severity.Info);
        }
    });

    /// <summary>Delete was pressed on the graph.</summary>
    /// <param name="node">The circle with the focus, if any.</param>
    /// <param name="link">The arrow whose chip has the focus, if any.</param>
    /// <returns>A task that completes when it is gone, or was kept.</returns>
    [JSInvokable]
    public Task DeletePressed(string? node, string? link) => InvokeAsync(() =>
        CantEdit || (node is not null && Graph?.Tiles.Any(tile => tile.Key == node) == true) ? Task.CompletedTask
            : RemoveAsync(node is not null ? OntologySelection.OfThing(node) : Graph?.Edges.FirstOrDefault(edge => edge.Key == link)?.Selection ?? Selection));

    /// <summary>The empty canvas was double-clicked: something can be added there.</summary>
    /// <param name="x">The place in the picture, from the left.</param>
    /// <param name="y">The place in the picture, from the top.</param>
    /// <param name="left">The place on the canvas, from the left.</param>
    /// <param name="top">The place on the canvas, from the top.</param>
    /// <returns>A task that completes when the menu shows.</returns>
    [JSInvokable]
    public Task BackgroundDoubleClicked(double x, double y, double left, double top) => InvokeAsync(() =>
    {
        _menu = CantEdit ? null : new AddMenu(left, top, x, y);
        StateHasChanged();
    });

    /// <summary>A circle was double-clicked, or F2 was pressed on it: its name can be typed in place.</summary>
    /// <param name="node">The thing.</param>
    /// <returns>A task that completes when the field shows.</returns>
    [JSInvokable]
    public Task NodeDoubleClicked(string node) => InvokeAsync(() =>
    {
        if (Graph?.Tiles.FirstOrDefault(tile => tile.Key == node) is { } tile && !CantEdit)
        {
            _ = OpenBoxAsync(tile.Source);
        }
        else if (!CantEdit && Model.Document!.Classes.ContainsKey(node))
        {
            StartRename(node);
            StateHasChanged();
        }
    });

    private static string MarkOf(OntologyChangeKind change) => change == OntologyChangeKind.Added ? "+" : "~";

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    // On the circle's edge, to the right (1) or the left (-1) of its lowest point.
    private static string NearStyle(GraphNode node, int side) => Css($"left:{node.X + (side * (node.Radius * 0.72)):0.##}px;top:{node.Y + (node.Radius * 0.72):0.##}px");

    private string IsChosen(OntologySelection selection) => Selection == selection ? " chosen" : string.Empty;

    // A link can be confirmed itself and still be drawn as a draft, because a thing at its end is one.
    private bool IsConfirmed(GraphEdge edge) =>
        !string.Equals(Picture.Document?.SlotOf(edge.Thing, edge.Link)?.Annotation(OntologyAnnotations.Status), OntologyAnnotations.Draft, StringComparison.OrdinalIgnoreCase);

    private void OpenMenu() => _menu = _menu is null ? new AddMenu(12, 12, null, null) : null;

    private void CloseMenu() => (_menu, _refocus) = (null, _focused);

    private async Task AddAsync(AddThingKind kind)
    {
        var at = _menu;
        _menu = null;
        switch (kind)
        {
            case AddThingKind.Table:
                await AddFromTablesAsync(null);
                break;
            case AddThingKind.Column:
                await AddFromColumnAsync();
                break;
            case AddThingKind.Blank:
                await AddBlankAsync(at);
                break;
            default:
                await AddSource.InvokeAsync();
                break;
        }
    }

    private async Task AddFromTablesAsync(string? source)
    {
        if (Model.Document is not { } document || await AddThingDialog.ShowAsync(Dialogs, document, Model.Suggested, source) is not { } choice)
        {
            return;
        }

        if (choice.AddSource)
        {
            await AddSource.InvokeAsync();
        }
        else if (choice.Things is [var first, ..] things && Model.Suggested is { } suggested)
        {
            var what = things.Count == 1 ? $"Add {first}" : string.Create(CultureInfo.InvariantCulture, $"Add {things.Count} things");
            Say(await EditAsync(now => OntologyMapEdits.AddSuggested(now, suggested, things), what, () => OntologySelection.OfThing(first)));
        }
    }

    private async Task AddFromColumnAsync()
    {
        if (Model.Document is not { } document || await ColumnThingDialog.ShowAsync(Dialogs, document) is not { } choice)
        {
            return;
        }

        string? made = null;
        Say(await EditAsync(
            now =>
            {
                (now, made, _) = OntologyMapEdits.AddColumnThing(now, choice.Thing, choice.Detail, choice.Name);
                return now;
            },
            $"Make {choice.Thing}'s {choice.Detail} a thing",
            () => OntologySelection.OfThing(made!)));
    }

    private async Task AddBlankAsync(AddMenu? at)
    {
        var place = at is { X: { } x, Y: { } y } ? new CanvasPoint(x, y) : _canvas is null ? null : await _canvas.InvokeAsync<CanvasPoint?>("centre");
        string? made = null;
        var problem = await EditAsync(
            now =>
            {
                (now, made) = OntologyMapEdits.AddBlankThing(now);
                StartRename(made);
                return now;
            },
            "Add a blank thing",
            () => OntologySelection.OfThing(made!),
            layout => place is null ? layout : layout.With(made!, new ThingPlace(OnGrid(place.X), OnGrid(place.Y), layout.Things.Count % ThingColours.Count)));
        if (problem is not null)
        {
            _renaming = null;
            Say(problem);
        }
    }

    private static double OnGrid(double at) => Math.Clamp(Math.Round(at / GraphLayout.Grid) * GraphLayout.Grid, -OntologyLayout.MaxCoordinate, OntologyLayout.MaxCoordinate);

    private void Say(string? problem)
    {
        if (problem is not null)
        {
            Snackbar.Add(problem, Severity.Warning);
        }
    }

    private async Task TidyUpAsync()
    {
        Model.Place(Picture.Tidied(), "Tidy up");
        await Changed.InvokeAsync(null);
        await CallAsync("fit");
    }

    private Task ConfirmThingAsync(string thing) => EditAsync(document => OntologyMapEdits.Confirm(document, thing), $"Confirm {thing}");

    private async Task ConfirmLinkAsync(GraphEdge edge)
    {
        if (Model.Document is { } document && OntologyMapEdits.WhyNotConfirm(document, edge.Thing, edge.Link) is { } reason)
        {
            // The panel has what is missing.
            await SelectionChanged.InvokeAsync(edge.Selection);
            Snackbar.Add($"It can't be confirmed yet. {reason}", Severity.Info);
            return;
        }

        await EditAsync(now => OntologyMapEdits.ConfirmLink(now, edge.Thing, edge.Link, null), $"Confirm: {edge.Sentence.TrimEnd('.')}");
    }

    private Task TurnBackAsync(GraphEdge edge) => EditAsync(
        document => OntologyMapEdits.RejectLink(document, edge.Thing, edge.Link), $"Not a link: {edge.Sentence.TrimEnd('.')}", () => OntologySelection.OfThing(edge.Thing));

    private void StartRename(string thing) => (_renaming, _newName, _startsRename) = (thing, thing, true);

    private async Task RenameKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            _refocus = _renaming;
            _renaming = null;
        }
        else if (args.Key == "Enter")
        {
            await SaveNameAsync();
            _refocus = _focused;
        }
    }

    // Enter saves, and so does leaving the field; the field that goes away after Enter is left too, and does nothing then.
    private async Task SaveNameAsync()
    {
        if (_renaming is not { } thing)
        {
            return;
        }

        _renaming = null;
        _focused = thing;
        var to = OntologyMapEdits.NameFrom(_newName);
        if (to.Length == 0 || to == thing)
        {
            return;
        }

        _focused = to;
        Say(await EditAsync(document => OntologyMapEdits.Rename(document, thing, to), $"Rename {thing} to {to}", () => OntologySelection.OfThing(to)));
    }

    private sealed record AddMenu(double Left, double Top, double? X, double? Y);
}
