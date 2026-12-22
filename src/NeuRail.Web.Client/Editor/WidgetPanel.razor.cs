using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The widget panel (R1.26): opened with the round +, floating over the canvas or pinned to dock at its left; search
/// over names, keywords, categories and descriptions; collapsible categories in the order a flow is built; click to add a widget in the
/// middle of the canvas, or drag it onto the canvas. Its Designer and Expert toggle switches how cards show advanced
/// settings (R1.50). Designer view leaves out the widgets whose audience is experts, which a simpler widget replaces
/// there (R2.3, R4.20); a workflow that already has one still shows and runs it in either view. A search ranks its
/// matches in one list (<see cref="WidgetSearch"/>, R4.19).
/// </summary>
public sealed partial class WidgetPanel
{
    private readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);
    private string? _search;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    /// <summary>Whether the panel floats or is docked.</summary>
    [Parameter]
    public WidgetPanelMode Mode { get; set; }

    /// <summary>Receives the new mode when the pin is pressed.</summary>
    [Parameter]
    public EventCallback<WidgetPanelMode> ModeChanged { get; set; }

    /// <summary>Receives the new view when the toggle changes.</summary>
    [Parameter]
    public EventCallback<EditorView> ViewChanged { get; set; }

    /// <summary>Receives the type of a widget clicked to be added.</summary>
    [Parameter]
    public EventCallback<string> OnAdd { get; set; }

    /// <summary>Closes the panel.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    private string PanelClass => Mode == WidgetPanelMode.Docked ? "panel docked" : "panel floating canvas-overlay";

    /// <summary>The heading of the one list a search shows, best match first.</summary>
    public const string ResultsHeading = "Results";

    // Without a search: the categories in the order a flow is built (R4.20), widgets by name. With one: one list, best
    // match first (R4.19), since a ranking cut up by category would put a weaker match above a better one.
    private IReadOnlyList<IGrouping<string, WidgetDescriptor>> Groups => string.IsNullOrWhiteSpace(_search)
        ?
        [
            .. Offered
                .OrderBy(widget => widget.Name, StringComparer.CurrentCultureIgnoreCase)
                .GroupBy(widget => widget.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Min(widget => widget.CategoryOrder))
                .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase),
        ]
        : [.. WidgetSearch.Find(Offered, _search).GroupBy(_ => ResultsHeading)];

    // Designer view leaves out the widgets for experts (R2.3), by their own metadata (R4.20).
    private IEnumerable<WidgetDescriptor> Offered =>
        Session.Model.Catalog.Where(widget => Session.View == EditorView.Expert || widget.Audience != WidgetAudience.Expert);

    private void Toggle(string category)
    {
        if (!_collapsed.Remove(category))
        {
            _collapsed.Add(category);
        }
    }

    private Task TogglePinAsync() =>
        ModeChanged.InvokeAsync(Mode == WidgetPanelMode.Docked ? WidgetPanelMode.Floating : WidgetPanelMode.Docked);

    private Task SetViewAsync(EditorView view)
    {
        Session.View = view;
        return ViewChanged.InvokeAsync(view);
    }
}
