using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>
/// The ontology as a graph (M18.2, spec §6): circles, arrows and a box per source that a person moves around, selects and
/// searches. The canvas module follows the pointer and reports finished gestures, so nothing renders per pointer move.
/// Everything the pointer does, the keyboard does: arrow keys walk the circles, Enter selects, Shift with an arrow moves.
/// </summary>
public sealed partial class OntologyGraphView : IAsyncDisposable
{
    private static readonly string[] Heads = ["confirmed", "draft", "selected", "kind", "suggested"];

    private ElementReference _root;
    private IJSObjectReference? _module;
    private IJSObjectReference? _canvas;
    private DotNetObjectReference<OntologyGraphView>? _self;
    private bool _disposed;
    private double _zoom = 1;
    private string? _text;
    private IReadOnlyList<GraphHit> _hits = [];
    private string? _focused;
    private bool _legend;
    private bool _guessSeen;
    private OntologyGraph? _drawn;
    private HashSet<string>? _near;
    private readonly CancellationTokenSource _gone = new();
    private string? _show;
    private HashSet<string> _confirmedNow = [];
    private HashSet<string> _newNow = [];

    /// <summary>What to draw, and where.</summary>
    [Parameter]
    [EditorRequired]
    public OntologyPicture Picture { get; set; } = default!;

    /// <summary>Told of a link that was just drawn, before it shows.</summary>
    [Parameter]
    public Action<OntologySelection>? LinkAdded { get; set; }

    /// <summary>Raised when someone wants to add a source.</summary>
    [Parameter]
    public EventCallback AddSource { get; set; }

    /// <summary>What is selected.</summary>
    [Parameter]
    public OntologySelection Selection { get; set; } = OntologySelection.Whole;

    /// <summary>Raised when someone selects something else, or nothing.</summary>
    [Parameter]
    public EventCallback<OntologySelection> SelectionChanged { get; set; }

    /// <summary>Whether the ontology was checked on data since it was opened.</summary>
    [Parameter]
    public bool Checked { get; set; }

    /// <summary>Whether the graph is only to look at: nothing on it adds, confirms, renames or removes, and it says nothing of drafts.</summary>
    [Parameter]
    public bool ReadOnly { get; set; }

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    private string HowTo => "Ontology graph: drag the background to pan, the wheel zooms, arrow keys go from circle to circle, Enter selects, Shift with an arrow key moves"
        + (ReadOnly ? string.Empty : ", F shows one circle with its neighbours, F2 renames, Delete removes, Escape selects nothing");

    private OntologyGraph? Graph => Picture.Graph;

    private bool IsEmpty => Graph is not { Nodes.Count: > 0 };

    private bool IsDark => Preferences.Current.Theme == ThemeMode.Dark;

    private string Zoom => string.Create(CultureInfo.InvariantCulture, $"{_zoom * 100:0}%");

    // Someone opens a guess: only drafts, and no link was ever measured.
    private bool IsGuess => !ReadOnly && !_guessSeen && !Checked && Graph!.Nodes.All(node => node.State == GraphState.Draft)
        && !Picture.Document!.Slots.Values.Any(slot => slot.Annotation(OntologyAnnotations.Match) is not null);

    // The one circle Tab stops at; the arrow keys go on from there, and Tab goes on to its chips.
    private string? Reachable => new[] { _focused, Selection.Thing }.FirstOrDefault(thing => thing is not null && Picture.Document!.Classes.ContainsKey(thing) && Graph!.Shows(thing)) ?? Graph!.Nodes.FirstOrDefault(node => Graph.Shows(node.Thing))?.Thing;

    /// <summary>Glides to a thing or a link.</summary>
    /// <param name="selection">The thing or link; nothing for the whole ontology.</param>
    /// <returns>A task that completes when the glide has started.</returns>
    public async Task FlyToAsync(OntologySelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        await OpenAroundAsync(selection);
        var target = selection.Kind is OntologySelectionKind.Link or OntologySelectionKind.IsA
            ? Graph?.Edges.FirstOrDefault(edge => edge.Selection == selection)?.Key
            : selection.Thing;
        if (target is not null)
        {
            await CallAsync("flyTo", target);
        }
    }

    /// <summary>A circle was moved.</summary>
    /// <param name="node">The thing.</param>
    /// <param name="x">Its centre, from the left.</param>
    /// <param name="y">Its centre, from the top.</param>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task NodeMoved(string node, double x, double y) => Graph?.Tiles.FirstOrDefault(tile => tile.Key == node) is { } tile
        ? BoxMoved(tile.Source, Steps(x - tile.X), Steps(y - tile.Y))
        : PlaceAsync(Picture.Moved(node, x, y), $"Move {node}");

    /// <summary>A box was moved with everything in it.</summary>
    /// <param name="source">The source.</param>
    /// <param name="dx">How far to the right.</param>
    /// <param name="dy">How far down.</param>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task BoxMoved(string source, double dx, double dy) => PlaceAsync(Picture.BoxMoved(source, dx, dy), $"Move {ThingLook.SourceName(source)}");

    /// <summary>A circle was pressed.</summary>
    /// <param name="node">The thing.</param>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task NodeClicked(string node)
    {
        if (Picture.Document?.Classes.ContainsKey(node) != true)
        {
            // A tile or something proposed: the panel's overview has the list.
            return SelectAsync(OntologySelection.Whole);
        }

        _focused = node;
        return SelectAsync(OntologySelection.OfThing(node));
    }

    /// <summary>An arrow or its chip was pressed.</summary>
    /// <param name="link">The arrow's key.</param>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task LinkClicked(string link) =>
        Graph?.Edges.FirstOrDefault(edge => edge.Key == link) is { } edge ? SelectAsync(edge.Selection) : SelectAsync(OntologySelection.Whole);

    /// <summary>The background was pressed, or Escape: nothing is selected.</summary>
    /// <returns>A task that completes when the page knows.</returns>
    [JSInvokable]
    public Task BackgroundClicked()
    {
        _menu = null;
        return SelectAsync(OntologySelection.Whole);
    }

    /// <summary>An arrow key was pressed on a circle: the nearest one that way takes the focus.</summary>
    /// <param name="node">The thing with the focus.</param>
    /// <param name="key">The key, such as <c>ArrowLeft</c>.</param>
    /// <returns>A task that completes when the focus moved.</returns>
    [JSInvokable]
    public async Task ArrowPressed(string node, string key)
    {
        if (Graph is null || key is null || !Enum.TryParse<GraphDirection>(key.Replace("Arrow", string.Empty, StringComparison.Ordinal), out var direction)
            || GraphNavigation.Next([.. Graph.Nodes.Where(each => Graph.Shows(each.Thing))], Graph.Edges, node, direction) is not { } next)
        {
            return;
        }

        _focused = next;
        await InvokeAsync(StateHasChanged);
        await CallAsync("focusNode", next);
    }

    /// <summary>The view was panned or zoomed.</summary>
    /// <param name="x">The world's left edge in the canvas.</param>
    /// <param name="y">The world's top edge in the canvas.</param>
    /// <param name="zoom">The zoom, 1 for 100%.</param>
    [JSInvokable]
    public void ViewportChanged(double x, double y, double zoom)
    {
        if (Math.Abs(zoom - _zoom) > 0.001)
        {
            _zoom = zoom;
            _ = InvokeAsync(StateHasChanged);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            await _gone.CancelAsync();
            _gone.Dispose();
        }

        _disposed = true;
        Preferences.Changed -= OnPreferencesChanged;
        try
        {
            if (_canvas is not null)
            {
                await _canvas.InvokeVoidAsync("dispose");
                await _canvas.DisposeAsync();
                _canvas = null;
            }

            if (_module is not null)
            {
                await _module.DisposeAsync();
                _module = null;
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is gone, and its listeners with it.
        }

        _self?.Dispose();
        _self = null;
    }

    /// <inheritdoc />
    protected override void OnInitialized() => Preferences.Changed += OnPreferencesChanged;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && RendererInfo.IsInteractive)
        {
            _self = DotNetObjectReference.Create(this);
            _module = await JS.InvokeAsync<IJSObjectReference>("import", WorkflowCanvas.ModulePath);
            _canvas = await _module.InvokeAsync<IJSObjectReference>("attachGraph", _root, _self, new { grid = GraphLayout.Grid, edge = GraphLayout.BoxEdge, top = GraphLayout.BoxTop });
            if (_disposed)
            {
                await DisposeAsync();
            }
        }

        await CallAsync("refresh");
        if (_show is { } added)
        {
            _show = null;
            await CallAsync("show", added);
        }

        if (_showGuesses)
        {
            _showGuesses = false;
            await CallAsync("showGuesses");
        }

        if (_startsRename)
        {
            _startsRename = false;
            await CallAsync("select", _rename);
        }

        if (_refocus is { } renamed)
        {
            _refocus = null;
            await CallAsync("focusNode", renamed);
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        _near = Focused is null ? null : NearTo(Focused);
        if (ReferenceEquals(_drawn, Graph))
        {
            return;
        }

        // What an edit just confirmed or added shows it for a moment; opening a graph isn't an edit.
        var drafts = _drawn?.Nodes.Where(node => node.State == GraphState.Draft).Select(node => node.Thing).Concat(_drawn.Edges.Where(edge => edge.State == GraphState.Draft).Select(edge => edge.Key)).ToHashSet() ?? [];
        var known = _drawn?.Edges.Select(edge => edge.Key).ToHashSet();
        _confirmedNow = [.. Graph?.Nodes.Where(node => node.State == GraphState.Confirmed && drafts.Contains(node.Thing)).Select(node => node.Thing) ?? [],
            .. Graph?.Edges.Where(edge => edge.State == GraphState.Confirmed && drafts.Contains(edge.Key)).Select(edge => edge.Key) ?? []];
        _newNow = known is null ? [] : [.. Graph?.Edges.Select(edge => edge.Key).Where(key => !known.Contains(key)) ?? []];
        // A thing that an edit just added, wherever it was made, is brought into view.
        _show = _drawn is not null && Selection is { Kind: OntologySelectionKind.Thing, Thing: { } thing } && _drawn.Nodes.All(node => node.Thing != thing) ? thing : null;
        Arrive(_drawn, Graph);
        // The links count too: Chat doesn't use one that is still a draft.
        if (_confirmedNow.Count > 0 && Graph is { } now && now.Nodes.All(node => node.State == GraphState.Confirmed) && now.Edges.All(edge => edge.State == GraphState.Confirmed))
        {
            _ = SayEverythingAsync();
        }

        _drawn = Graph;
    }

    // A tile stands in the middle of its box, which can be half a step off the grid; its things stay on it.
    private static double Steps(double by) => Math.Round(by / GraphLayout.Grid, MidpointRounding.AwayFromZero) * GraphLayout.Grid;

    private static string Css(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Members(GraphBox box) => JsonSerializer.Serialize(box.Things);

    private static string StateClass(GraphState state) => state.ToString().ToLowerInvariant();

    private string Pressed(OntologySelection selection) => Selection == selection ? "true" : "false";

    private bool IsNear(GraphEdge edge) => Reachable is { } thing && (edge.Thing == thing || edge.Target == thing);

    private string NodeClass(GraphNode node) =>
        $"node {StateClass(node.State)}{(Selection.Kind == OntologySelectionKind.Thing && Selection.Thing == node.Thing ? " selected" : string.Empty)}{(IsQuiet(node) ? " quiet" : string.Empty)}{(_confirmedNow.Contains(node.Thing) ? " just-confirmed" : string.Empty)}{(_arrived.ContainsKey(node.Thing) ? " just-arrived" : string.Empty)}";

    private string EdgeClass(GraphEdge edge) =>
        $"edge {StateClass(edge.State)}{(edge.Kind == GraphEdgeKind.IsA ? " kind" : string.Empty)}{(Selection == edge.Selection ? " selected" : string.Empty)}{(IsQuiet(edge) ? " quiet" : string.Empty)}{(_confirmedNow.Contains(edge.Key) ? " just-confirmed" : string.Empty)}{(_newNow.Contains(edge.Key) ? " just-added" : string.Empty)}";

    private string ChipClass(GraphEdge edge) => $"chip {EdgeClass(edge)[5..]}";

    private string HeadOf(GraphEdge edge) => Selection == edge.Selection ? "selected" : edge.Kind == GraphEdgeKind.IsA ? "kind" : StateClass(edge.State);

    // The circles fade in one after another when the graph first shows, all within 0.4 s however many there are.
    private string NodeStyle(GraphNode node, int index, int count) => Css(
        $"left:{node.X - node.Radius:0.##}px;top:{node.Y - node.Radius:0.##}px;width:{2 * node.Radius}px;height:{2 * node.Radius}px;--thing:{ThingColours.Fill(node.Colour, IsDark)};--on-thing:{ThingColours.Text(IsDark)};--wait:{300.0 * index / count:0}ms{(_arrived.GetValueOrDefault(node.Thing) is var from && from != default ? Css($";--from-x:{from.X:0.##}px;--from-y:{from.Y:0.##}px") : string.Empty)}");

    // A step that changes the picture only. A circle dropped where it was is drawn again, since the pointer moved it.
    private Task PlaceAsync(OntologyLayout layout, string what) => InvokeAsync(async () =>
    {
        if (ReferenceEquals(layout, Picture.Layout))
        {
            StateHasChanged();
            return;
        }

        Model.Place(layout, what);
        await Changed.InvokeAsync(null);
    });

    private Task SelectAsync(OntologySelection selection) => InvokeAsync(() => SelectionChanged.InvokeAsync(selection));

    private void Find(string? text)
    {
        _text = text;
        _hits = Picture.Document is null ? [] : GraphSearch.Find(Picture.Document, text);
    }

    private async Task FindKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Enter" && _hits.Count > 0)
        {
            await GoToAsync(_hits[0]);
        }
        else if (args.Key == "Escape")
        {
            Find(null);
        }
    }

    private async Task GoToAsync(GraphHit hit)
    {
        Find(null);
        _focused = hit.Selection.Thing;
        await SelectionChanged.InvokeAsync(hit.Selection);
        await FlyToAsync(hit.Selection);
    }

    private void OnPreferencesChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task CallAsync(string method, params object?[] args)
    {
        if (_canvas is not null)
        {
            try
            {
                await _canvas.InvokeVoidAsync(method, args);
            }
            catch (JSDisconnectedException)
            {
                // The page is closing.
            }
        }
    }
}
