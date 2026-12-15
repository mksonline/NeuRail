using NeuRail.Core.Descriptors;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The widget panel (R1.26): opened with the round +, floating over the canvas or pinned to dock at its left; search
/// over names, descriptions and categories; collapsible categories in a fixed order; click to add a widget in the
/// middle of the canvas, or drag it onto the canvas. Its Designer and Expert toggle switches how cards show advanced
/// settings (R1.50). Designer view leaves out the widgets in <see cref="ExpertOnly"/>, which a simpler widget replaces
/// there (R2.3); a workflow that already has one still shows and runs it in either view.
/// </summary>
public sealed partial class WidgetPanel
{
    /// <summary>
    /// The widgets the panel offers only in Expert view: Document Loader, which Data Source replaces in Designer view
    /// (R2.3).
    /// </summary>
    public static readonly IReadOnlySet<string> ExpertOnly = new HashSet<string>(StringComparer.Ordinal) { "flowchemy.document-loader" };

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

    private IReadOnlyList<IGrouping<string, WidgetDescriptor>> Groups =>
    [
        .. Session.Model.Catalog
            .Where(Matches)
            .OrderBy(widget => widget.Name, StringComparer.CurrentCultureIgnoreCase)
            .GroupBy(widget => widget.Category, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => CategoryColors.SortKey(group.Key), StringComparer.Ordinal),
    ];

    private bool Matches(WidgetDescriptor widget)
    {
        if (Session.View == EditorView.Designer && ExpertOnly.Contains(widget.TypeId))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_search))
        {
            return true;
        }

        var term = _search.Trim();
        return widget.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || widget.Category.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || (widget.Description?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false);
    }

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
