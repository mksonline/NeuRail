using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>An answer to something proposed on the graph.</summary>
/// <param name="Key">The proposal's key (<see cref="GraphGuess.Key"/>).</param>
/// <param name="Yes">Whether it is accepted.</param>
public sealed record GraphAnswer(string Key, bool Yes);

/// <summary>A detail someone drags out of the panel onto the graph.</summary>
/// <param name="Thing">The thing it is on.</param>
/// <param name="Detail">The detail.</param>
public sealed record DraggedDetail(string Thing, string Detail);

/// <content>What the graph does beyond editing: proposals, a tried question, the focus on one thing, collapsed boxes, the small map and what moves.</content>
public sealed partial class OntologyGraphView
{
    // More drafts than this and none of them moves: a screen full of motion says nothing.
    private const int LivelyDrafts = 12;

    // How long the graph says that everything is understood.
    private static readonly TimeSpan Moment = TimeSpan.FromSeconds(3);

    private bool _everything;
    private Dictionary<string, (double X, double Y)> _arrived = [];
    private bool _showGuesses;

    /// <summary>What Chat would do with the question being tried; <see langword="null"/> without one.</summary>
    [Parameter]
    public QuestionPreview? Preview { get; set; }

    /// <summary>The thing shown with only its neighbours; <see langword="null"/> to show all.</summary>
    [Parameter]
    public string? Focused { get; set; }

    /// <summary>Raised when someone focuses on a thing or stops.</summary>
    [Parameter]
    public EventCallback<string?> FocusedChanged { get; set; }

    /// <summary>The detail being dragged out of the panel.</summary>
    [Parameter]
    public DraggedDetail? Dragged { get; set; }

    /// <summary>Raised when it was dropped here.</summary>
    [Parameter]
    public EventCallback<DraggedDetail?> DraggedChanged { get; set; }

    /// <summary>Raised when someone accepts or dismisses something proposed.</summary>
    [Parameter]
    public EventCallback<GraphAnswer> Answered { get; set; }

    /// <summary>Raised when someone is done with the question.</summary>
    [Parameter]
    public EventCallback QuestionEnded { get; set; }

    private bool IsLarge => Graph is { Nodes.Count: > OntologyPicture.ManyThings };

    // Drafts breathe while there are few of them, and nothing else asks for attention.
    private bool IsLively => Preview is null && Focused is null && Graph is { } graph
        && graph.Nodes.Count(node => node.State == GraphState.Draft) + graph.Edges.Count(edge => edge.State == GraphState.Draft) is > 0 and <= LivelyDrafts;

    /// <summary>Shows a thing with everything it is linked to in view.</summary>
    /// <param name="thing">The thing.</param>
    /// <returns>A task that completes when the canvas is told.</returns>
    public async Task FrameAsync(string thing)
    {
        await OpenAroundAsync(OntologySelection.OfThing(thing));
        // One argument that is a list, not a list of arguments.
        object ends = NearTo(thing).Select(EndOf).Distinct().ToArray();
        await CallAsync("frame", ends);
    }

    private HashSet<string> NearTo(string thing) =>
        [thing, .. (Graph?.Edges ?? []).Where(edge => edge.Thing == thing || edge.Target == thing).SelectMany(edge => new[] { edge.Thing, edge.Target })];

    /// <summary>Escape was pressed on the graph: it ends the question, or the focus on one thing, or else the selection.</summary>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task EscapePressed() => InvokeAsync(() => _menu is not null || (Preview is null && Focused is null) ? BackgroundClicked()
        : Preview is not null ? QuestionEnded.InvokeAsync() : FocusedChanged.InvokeAsync(null));

    // What a question or the focus leaves out goes quiet: an outline with its text at full contrast.
    private bool IsQuiet(GraphNode node) => Preview is { } preview ? !preview.Things.Contains(node.Thing) : _near?.Contains(node.Thing) == false;

    private bool IsQuiet(GraphEdge edge) => Preview is { } preview ? !preview.Uses(edge) : Focused is { } thing && edge.Thing != thing && edge.Target != thing;

    private bool IsQuiet(GraphBundle bundle) => Preview is { } preview
        ? !Graph!.Edges.Any(edge => preview.Uses(edge) && EndOf(edge.Thing) == bundle.From && EndOf(edge.Target) == bundle.To)
        : Focused is { } thing && EndOf(thing) != bundle.From && EndOf(thing) != bundle.To;

    private bool IsQuiet(GraphTile tile) => Graph!.Nodes.Where(node => EndOf(node.Thing) == tile.Key).All(IsQuiet);

    private string EndOf(string thing) => Graph!.Inside.GetValueOrDefault(thing, thing);

    private bool Flows(GraphEdge edge) => Preview?.Uses(edge) == true;

    private Task NodeKeyAsync(string thing, KeyboardEventArgs args) =>
        args.Key is "f" or "F" && !args.CtrlKey && !args.MetaKey && !args.AltKey ? FocusedChanged.InvokeAsync(Focused == thing ? null : thing) : Task.CompletedTask;

    private Task AnswerAsync(GraphGuess guess, bool yes) => Answered.InvokeAsync(new GraphAnswer(guess.Key, yes));

    // An opened box is shown whole: from as far out as its tile was, its circles are specks.
    private async Task OpenBoxAsync(string source)
    {
        await CollapseAsync(source, false);
        await CallAsync("showBox", source);
    }

    private Task CollapseAsync(string source, bool collapsed) =>
        PlaceAsync(Picture.Layout.Collapse(source, collapsed), $"{(collapsed ? "Collapse" : "Open")} {ThingLook.SourceName(source)}");

    // A thing in a collapsed box is shown by opening the box.
    private async Task OpenAroundAsync(OntologySelection selection)
    {
        if (Graph is { } graph && !CantEdit)
        {
            var target = graph.Edges.FirstOrDefault(edge => edge.Selection == selection)?.Target;
            foreach (var tile in graph.Tiles.Where(tile => new[] { selection.Thing, target }.OfType<string>().Any(thing => EndOf(thing) == tile.Key)))
            {
                await CollapseAsync(tile.Source, false);
            }
        }
    }

    private async Task DropDetailAsync(DragEventArgs args)
    {
        if (Dragged is not { } dragged || CantEdit)
        {
            return;
        }

        // The drop ends the drag here: the panel's row, which would say so, can be gone by then.
        await DraggedChanged.InvokeAsync(null);
        var at = _canvas is null ? null : await _canvas.InvokeAsync<CanvasPoint?>("toWorld", args.ClientX, args.ClientY);
        Say(await MakeThingAsync(dragged.Thing, dragged.Detail, (layout, made) =>
            at is null ? layout : layout.With(made, new Api.ThingPlace(OnGrid(at.X), OnGrid(at.Y), layout.Things.Count % ThingColours.Count))));
    }

    // Circles that weren't there the last time come in: one made from a column out of the circle it was in, others where they are.
    private void Arrive(OntologyGraph? before, OntologyGraph? now)
    {
        _arrived = [];
        var proposed = before?.Guesses.Select(guess => guess.Key).ToHashSet(StringComparer.Ordinal);
        _showGuesses = proposed is not null && now?.Guesses.Any(guess => guess.Node is not null && !proposed.Contains(guess.Key)) == true;
        if (before is null || now is null || Picture.Document is not { } document)
        {
            return;
        }

        var places = now.Nodes.ToDictionary(node => node.Thing, StringComparer.Ordinal);
        var known = before.Nodes.Select(node => node.Thing).ToHashSet(StringComparer.Ordinal);
        var was = before.Nodes.Select(node => (node.X, node.Y)).ToHashSet();
        foreach (var node in now.Nodes.Where(node => !known.Contains(node.Thing) && !was.Contains((node.X, node.Y))))
        {
            var parent = document.ValuesOf(node.Thing) is null ? null
                : now.Edges.FirstOrDefault(edge => edge.Target == node.Thing && edge.Thing != node.Thing)?.Thing;
            _arrived[node.Thing] = parent is null ? (0, 0) : (places[parent].X - node.X, places[parent].Y - node.Y);
        }
    }

    // The last draft was just confirmed: said once, for a moment.
    private async Task SayEverythingAsync()
    {
        _everything = true;
        try
        {
            await Task.Delay(Moment, _gone.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        _everything = false;
        await InvokeAsync(StateHasChanged);
    }
}
