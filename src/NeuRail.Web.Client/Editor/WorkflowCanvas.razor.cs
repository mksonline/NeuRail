using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The canvas adapter (DEC-004, R1.25, R1.28): renders the workflow's cards and links and hands pointer work to the
/// canvas module (<c>js/canvas.js</c>), which pans, zooms, moves cards and draws links without a render per pointer
/// move. It turns finished gestures into changes of <see cref="EditorModel"/>: a card dropped, a link dropped on a
/// port (refused with a hint when the types don't fit), a widget dropped from the panel. The rest of the editor knows
/// only the model, so the canvas can be replaced.
/// </summary>
public sealed partial class WorkflowCanvas : IAsyncDisposable
{
    /// <summary>The address of the canvas module, relative to the app.</summary>
    public const string ModulePath = "./js/canvas.js";

    private ElementReference _root;
    private IJSObjectReference? _module;
    private IJSObjectReference? _canvas;
    private DotNetObjectReference<WorkflowCanvas>? _self;
    private string? _selectedLink;
    private LoopRoute? _refusedRoute;
    private int _showings;
    private int _refusedAt;
    private LinkPicker? _picker;
    private ElementReference _pickerSearch;
    private string? _pickerQuery;
    private bool _focusPicker;
    private bool _locked;
    private bool _disposed;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    /// <summary>Receives a hint for the user, such as why a link was refused.</summary>
    [Parameter]
    public EventCallback<string> OnHint { get; set; }

    /// <summary>Overlays drawn on the canvas, such as its buttons; mark them with the <c>canvas-overlay</c> class.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <summary>Gets whether card positions are locked.</summary>
    public bool Locked => _locked;

    private string RootClass => _locked ? "canvas locked" : "canvas";

    private EditorLink? SelectedLink => _selectedLink is null ? null : Session.Model.Links.FirstOrDefault(link => link.Key == _selectedLink);

    /// <summary>Zooms in or out around the middle of the canvas.</summary>
    /// <param name="factor">More than 1 zooms in.</param>
    /// <returns>A task that completes when done.</returns>
    public Task ZoomAsync(double factor) => CallAsync("zoomBy", factor);

    /// <summary>Fits every widget into view.</summary>
    /// <returns>A task that completes when done.</returns>
    public Task FitAsync() => CallAsync("fit");

    /// <summary>Locks or unlocks card positions (R1.25); panning and zooming still work.</summary>
    /// <param name="locked">Whether cards stay where they are.</param>
    /// <returns>A task that completes when done.</returns>
    public async Task SetLockedAsync(bool locked)
    {
        _locked = locked;
        await CallAsync("setLocked", locked);
        StateHasChanged();
    }

    /// <summary>Adds a widget in the middle of the visible canvas, as a click in the panel does (R1.26).</summary>
    /// <param name="typeId">The widget type.</param>
    /// <returns>A task that completes when the widget is added.</returns>
    public async Task AddAtCentreAsync(string typeId)
    {
        var centre = (_canvas is null ? null : await _canvas.InvokeAsync<CanvasPoint?>("centre")) ?? new CanvasPoint(450, 300);
        Add(typeId, centre.X - 150, centre.Y - 60);
    }

    /// <summary>Records a card moved by the canvas module.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="x">The new left edge.</param>
    /// <param name="y">The new top edge.</param>
    [JSInvokable]
    public void NodeMoved(string id, double x, double y) => Session.Model.MoveNode(id, x, y);

    /// <summary>Records a frame moved by the canvas module; its widgets move with it.</summary>
    /// <param name="id">The frame id.</param>
    /// <param name="x">The new left edge.</param>
    /// <param name="y">The new top edge.</param>
    [JSInvokable]
    public void FrameMoved(string id, double x, double y) => Session.Model.MoveFrame(id, x, y);

    /// <summary>Records a frame resized by the canvas module.</summary>
    /// <param name="id">The frame id.</param>
    /// <param name="width">The new width.</param>
    /// <param name="height">The new height.</param>
    [JSInvokable]
    public void FrameResized(string id, double width, double height) => Session.Model.ResizeFrame(id, width, height);

    /// <summary>Selects a widget whose header was pressed and released without moving it.</summary>
    /// <param name="id">The widget's id.</param>
    [JSInvokable]
    public void NodeClicked(string id) => Session.Selected = id;

    /// <summary>Records the viewport after a pan or zoom; it is saved with the workflow but isn't a change.</summary>
    /// <param name="x">The horizontal offset.</param>
    /// <param name="y">The vertical offset.</param>
    /// <param name="zoom">The zoom factor.</param>
    [JSInvokable]
    public void ViewportChanged(double x, double y, double zoom) => Session.Model.Viewport = new Viewport(x, y, zoom);

    /// <summary>Links an output to the port it was dropped on, or explains why not.</summary>
    /// <param name="fromNode">The source widget.</param>
    /// <param name="fromPort">Its output port.</param>
    /// <param name="toNode">The target widget.</param>
    /// <param name="toPort">Its input port.</param>
    /// <param name="toName">The named input, or <see langword="null"/>.</param>
    /// <returns>A task that completes when done.</returns>
    [JSInvokable]
    public async Task LinkDropped(string fromNode, string fromPort, string toNode, string toPort, string? toName)
    {
        var from = new PortAddress(fromNode, fromPort);
        var to = new PortAddress(toNode, toPort);
        if (Session.Model.Connect(from, to, toName) is { } problem)
        {
            // A link refused for closing a loop lights up the route it would close (R4.16), until the next change.
            _refusedRoute = Session.Model.LoopClosedBy(from, to);
            _refusedAt = Session.Model.Changes;
            await OnHint.InvokeAsync(problem);
            StateHasChanged();
        }
    }

    /// <summary>
    /// Opens the widget picker where a link from an output was dropped on the empty canvas: it lists the widgets that
    /// can take the output, and the one picked is added there, already linked.
    /// </summary>
    /// <param name="fromNode">The source widget.</param>
    /// <param name="fromPort">Its output port.</param>
    /// <param name="worldX">The drop point on the canvas.</param>
    /// <param name="worldY">The drop point on the canvas.</param>
    /// <param name="left">The drop point from the canvas element's left edge, for the picker.</param>
    /// <param name="top">The drop point from the canvas element's top edge, for the picker.</param>
    [JSInvokable]
    public void LinkReleased(string fromNode, string fromPort, double worldX, double worldY, double left, double top)
    {
        var from = new PortAddress(fromNode, fromPort);
        _picker = new LinkPicker(from, Session.Model.WidgetsTaking(from), new CanvasPoint(worldX, worldY), new CanvasPoint(left, top));
        _pickerQuery = null;
        _focusPicker = true;
        StateHasChanged();
    }

    /// <summary>Closes the widget picker; the module calls it for a press anywhere else on the canvas.</summary>
    [JSInvokable]
    public void PickerDismissed()
    {
        _picker = null;
        StateHasChanged();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        Session.Model.Changed -= Refresh;
        Session.Changed -= Refresh;
        try
        {
            if (_canvas is not null)
            {
                await _canvas.InvokeVoidAsync("dispose");
                await _canvas.DisposeAsync();
            }

            if (_module is not null)
            {
                await _module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is gone with its JavaScript.
        }

        _self?.Dispose();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Session.Model.Changed += Refresh;
        Session.Changed += Refresh;
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && RendererInfo.IsInteractive)
        {
            _self = DotNetObjectReference.Create(this);
            _module = await JS.InvokeAsync<IJSObjectReference>("import", ModulePath);
            var view = Session.Model.Viewport;
            _canvas = await _module.InvokeAsync<IJSObjectReference>("attach", _root, _self, new
            {
                x = view.X,
                y = view.Y,
                zoom = view.Zoom,
                grid = EditorModel.Grid,
                minFrame = new { width = EditorModel.MinFrameSize.Width, height = EditorModel.MinFrameSize.Height },
                locked = _locked,
                compatible = Compatibility(),
            });
            if (_disposed)
            {
                await DisposeAsync();
            }
        }

        await CallAsync("refresh");
        if (_showings != Session.Showings)
        {
            // An issue was opened (R7.12): its field, port, link or card comes into view, and a field takes the focus.
            _showings = Session.Showings;
            if (Session.Shown is { } shown)
            {
                await CallAsync("show", shown.WidgetId, shown.Property, shown.Port, shown.Frame);
            }
        }

        if (_focusPicker && _picker is { Widgets.Count: > 0 })
        {
            _focusPicker = false;
            await _pickerSearch.FocusAsync(preventScroll: true);
        }
    }

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    // For each data type, the input types it may link to, so the module can mark targets while linking.
    private Dictionary<string, string[]> Compatibility()
    {
        var types = Session.Model.Catalog.SelectMany(widget => widget.Inputs.Concat(widget.Outputs)).Select(port => port.DataType).Distinct(StringComparer.Ordinal).ToList();
        return types.ToDictionary(from => from, from => types.Where(to => Session.Model.CanLink(from, to)).ToArray(), StringComparer.Ordinal);
    }

    private void Refresh() => _ = InvokeAsync(StateHasChanged);

    private static string FrameStyle(EditorFrame frame) =>
        FormattableString.Invariant($"left: {frame.X}px; top: {frame.Y}px; width: {frame.Width}px; height: {frame.Height}px;");

    private string FrameTitle(EditorFrame frame) =>
        $"{Session.Model.Find(frame.Owner)?.DisplayName ?? frame.Owner}: {(CallsHelpers(frame) ? "it asks these helpers when it needs them" : "these widgets run once per item")}";

    private string FrameHint(EditorFrame frame) => "Drag to move the frame and its widgets. "
        + (CallsHelpers(frame) ? "Drop an Agent in the frame to make it a helper." : "Drop widgets in the frame to run them once per item.");

    private bool CallsHelpers(EditorFrame frame) => Session.Model.Find(frame.Owner)?.Descriptor?.Frame is { CallsHelpers: true };

    private void Add(string typeId, double x, double y)
    {
        try
        {
            Session.Selected = Session.Model.AddNode(typeId, x, y).Id;
        }
        catch (InvalidOperationException exception)
        {
            _ = OnHint.InvokeAsync(exception.Message);
        }
    }

    private async Task DropAsync(DragEventArgs args)
    {
        if (Session.DraggedWidget is not { } typeId)
        {
            return;
        }

        Session.DraggedWidget = null;
        var point = (_canvas is null ? null : await _canvas.InvokeAsync<CanvasPoint?>("toWorld", args.ClientX, args.ClientY))
            ?? new CanvasPoint(args.OffsetX, args.OffsetY);
        Add(typeId, point.X - 150, point.Y - 20);
    }

    private async Task PickAsync(string typeId)
    {
        if (_picker is not { } picker)
        {
            return;
        }

        await ClosePickerAsync();
        try
        {
            // The card's first input row sits about 60 px below its top edge, so the new input lands at the drop point.
            Session.Selected = Session.Model.AddLinked(typeId, picker.World.X + 24, picker.World.Y - 60, picker.From).Id;
        }
        catch (InvalidOperationException exception)
        {
            await OnHint.InvokeAsync(exception.Message);
        }
    }

    private string PickerTitle(LinkPicker picker)
    {
        var output = Session.Model.Find(picker.From.WidgetId)?.Descriptor?.Outputs.FirstOrDefault(port => port.Id == picker.From.PortId);
        return $"Add a widget that takes {output?.DataType}";
    }

    // The picker ranks like the panel's search (R4.19).
    private IReadOnlyList<WidgetDescriptor> PickerWidgets(LinkPicker picker) =>
        string.IsNullOrWhiteSpace(_pickerQuery) ? picker.Widgets : WidgetSearch.Find(picker.Widgets, _pickerQuery);

    private async Task PickerKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
        {
            await ClosePickerAsync();
        }
    }

    // Enter in the search adds the first widget it shows.
    private async Task SearchKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Enter" && _picker is { } picker && PickerWidgets(picker).FirstOrDefault() is { } first)
        {
            await PickAsync(first.TypeId);
        }
    }

    private async Task ClosePickerAsync()
    {
        if (_picker is not null)
        {
            _picker = null;
            await CallAsync("clearPending");
        }
    }

    // How a link reads in its hover chip: "Greeting · Text → Prompt Template · greeting (text)".
    private string LinkLabel(EditorLink link)
    {
        var source = Session.Model.Find(link.From.WidgetId);
        var target = Session.Model.Find(link.To.WidgetId);
        var output = source?.Descriptor?.Outputs.FirstOrDefault(port => port.Id == link.From.PortId);
        var input = target?.Descriptor?.Inputs.FirstOrDefault(port => port.Id == link.To.PortId);
        return $"{source?.DisplayName} · {output?.Label} → {target?.DisplayName} · {link.Name ?? input?.Label} ({output?.DataType})";
    }

    // The route of the last refused link, while the workflow is as it was then.
    private LoopRoute? RefusedRoute => _refusedRoute is not null && _refusedAt == Session.Model.Changes ? _refusedRoute : null;

    private string LinkClass(EditorLink link) =>
        (link.Key == _selectedLink ? "link selected" : "link")
        + (Session.Model.Loops().Links.Contains(link) ? " in-loop" : string.Empty)
        + (RefusedRoute?.Links.Contains(link) == true ? " loop-route" : string.Empty)
        + (Session.Shown?.Link is { } shown && shown.From == link.From.ToString() && shown.To == link.To.ToString() && shown.Name == link.Name ? " shown" : string.Empty);

    private string FrameClass(EditorFrame frame) => Session.Shown?.Frame == frame.Id ? "frame shown" : "frame";

    // A card's loop state (R4.16): on a loop the workflow holds, or on the route a refused link would close.
    private string? LoopOf(EditorNode node) =>
        RefusedRoute?.Widgets.Contains(node.Id) == true ? "loop-route"
        : Session.Model.Loops().Routes.ContainsKey(node.Id) ? "in-loop"
        : null;

    private void SelectLink(EditorLink link)
    {
        _refusedRoute = null;
        _selectedLink = link.Key;
        Session.Selected = null;
    }

    private void RemoveSelectedLink()
    {
        if (SelectedLink is { } link)
        {
            _selectedLink = null;
            Session.Model.RemoveLink(link);
        }
    }

    /// <summary>Removes the selected link or widget; the module calls it for Delete, unless a field has the focus.</summary>
    [JSInvokable]
    public void DeletePressed()
    {
        if (SelectedLink is not null)
        {
            RemoveSelectedLink();
        }
        else if (Session.Selected is { } id)
        {
            Session.Selected = null;
            Session.Model.RemoveNode(id);
        }
    }

    /// <summary>Clears the selection; the module calls it for a click on the background.</summary>
    [JSInvokable]
    public async Task BackgroundClicked()
    {
        await ClosePickerAsync();
        _selectedLink = null;
        _refusedRoute = null;
        Session.Selected = null;
        StateHasChanged();
    }

    private async Task CallAsync(string method, params object?[] args)
    {
        if (_canvas is not null && !_disposed)
        {
            try
            {
                await _canvas.InvokeVoidAsync(method, args);
            }
            catch (JSDisconnectedException)
            {
                // The page is going away.
            }
        }
    }
}

/// <summary>A point in canvas coordinates, as the canvas module returns it.</summary>
/// <param name="X">The horizontal coordinate.</param>
/// <param name="Y">The vertical coordinate.</param>
public sealed record CanvasPoint(double X, double Y);

/// <summary>The widget picker open for a link dropped on the empty canvas.</summary>
/// <param name="From">The output the link comes from.</param>
/// <param name="Widgets">The widget types that can take it.</param>
/// <param name="World">The drop point on the canvas.</param>
/// <param name="Screen">The drop point within the canvas element.</param>
internal sealed record LinkPicker(PortAddress From, IReadOnlyList<WidgetDescriptor> Widgets, CanvasPoint World, CanvasPoint Screen);
