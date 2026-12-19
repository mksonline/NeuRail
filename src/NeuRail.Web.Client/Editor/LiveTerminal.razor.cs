using Microsoft.AspNetCore.Components;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Api;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Live Terminal (R3.3): the run's lines as they arrive, each with an icon and a colour for its kind and indented
/// per widget; Simple shows what happened in plain words, Developer adds each trace entry's details and the lines only
/// developers need. Its toolbar steps over, steps into, continues or stops a paused run; every button is a native
/// button, so the keyboard reaches it with Tab, and the focus moves to Continue when the run pauses.
/// </summary>
public sealed partial class LiveTerminal
{
    private ElementReference _continueButton;
    private RunPaused? _focusedFor;

    /// <summary>Gets or sets the lines to show, already filtered.</summary>
    [Parameter, EditorRequired]
    public IEnumerable<ConsoleEntry> Lines { get; set; } = [];

    /// <summary>Gets or sets where the run waits now, or <see langword="null"/> while it runs or after it ended.</summary>
    [Parameter]
    public RunPaused? Paused { get; set; }

    /// <summary>
    /// Whether the widget the run waits before was edited since the run took it (DEC-091): Continue then becomes
    /// <i>Continue with my edits</i>.
    /// </summary>
    [Parameter]
    public bool HasEdits { get; set; }

    /// <summary>Gets or sets whether a run is in progress.</summary>
    [Parameter]
    public bool IsRunning { get; set; }

    /// <summary>Gets or sets the run's steps in order, for the timeline (R3.5).</summary>
    [Parameter]
    public IReadOnlyList<TimelineEntry> Timeline { get; set; } = [];

    /// <summary>Gets or sets whether the run reached the trace cap (R3.4).</summary>
    [Parameter]
    public bool TraceCapped { get; set; }

    /// <summary>Gets or sets a widget's label by id.</summary>
    [Parameter]
    public Func<string, string> LabelOf { get; set; } = id => id;

    /// <summary>Gets or sets whether the Developer view is on.</summary>
    [Parameter]
    public bool Developer { get; set; }

    /// <summary>Raised when the detail level changes.</summary>
    [Parameter]
    public EventCallback<bool> DeveloperChanged { get; set; }

    /// <summary>Raised to step, continue or stop the paused run.</summary>
    [Parameter]
    public EventCallback<RunCommand> OnControl { get; set; }

    /// <summary>Raised with a widget's id to show its step.</summary>
    [Parameter]
    public EventCallback<string> OnShowStep { get; set; }

    /// <summary>What the terminal says about a run that reached the trace cap (R3.4).</summary>
    public static string CappedText { get; } =
        $"This run reached the trace limit of {TraceEntry.MaxPerRun.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} entries; later entries weren't kept.";

    private bool IsPaused => Paused is not null;

    private string StateText => Paused switch
    {
        { } paused => PausedText(paused, LabelOf),
        _ when IsRunning => "Running.",
        _ => "Not running.",
    };

    /// <summary>Where a paused run waits, in words: before a widget or at one of its checkpoints, and in which item.</summary>
    /// <param name="paused">The pause.</param>
    /// <param name="labelOf">A widget's label by id.</param>
    /// <returns>Such as <c>Paused before LLM Chat.</c></returns>
    public static string PausedText(RunPaused paused, Func<string, string> labelOf)
    {
        ArgumentNullException.ThrowIfNull(paused);
        ArgumentNullException.ThrowIfNull(labelOf);
        var where = paused.Breakpoint == WidgetBase.BreakpointBefore
            ? $"Paused before {labelOf(paused.WidgetId)}"
            : $"Paused in {labelOf(paused.WidgetId)} at \"{paused.Breakpoint}\"";
        return paused.Item is { } item ? $"{where}, item {item + 1}." : where + ".";
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // Each new pause takes the focus to Continue once, so the keyboard can step on at once.
        if (Paused is { } paused && !ReferenceEquals(paused, _focusedFor))
        {
            _focusedFor = paused;
            try
            {
                await _continueButton.FocusAsync();
            }
            catch (InvalidOperationException)
            {
                // Not attached to a browser (prerendering or tests): nothing to focus.
            }
        }
        else if (Paused is null)
        {
            _focusedFor = null;
        }
    }
}
