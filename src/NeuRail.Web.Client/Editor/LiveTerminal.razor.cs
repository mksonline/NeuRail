using NeuRail.Core.Validation;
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

    /// <summary>
    /// Whether the run waits for an answer to a widget's question (R7.7). It isn't a pause: the toolbar's Step and Continue
    /// stay off.
    /// </summary>
    [Parameter]
    public bool Waiting { get; set; }

    /// <summary>Gets or sets whether a run is in progress.</summary>
    [Parameter]
    public bool IsRunning { get; set; }

    /// <summary>
    /// Gets or sets whether the run can be asked to pause (R8.16): its id is known and it has started. Pause is then
    /// on while it runs and doesn't already wait.
    /// </summary>
    [Parameter]
    public bool Started { get; set; }

    /// <summary>Gets or sets what the run waits for before it starts (R8.17), in words; <see langword="null"/> when it doesn't wait its turn.</summary>
    [Parameter]
    public string? Queued { get; set; }

    /// <summary>
    /// Gets or sets the workflow's open problems (R4.14): listed while nothing runs, one line per problem with its code
    /// and advice, each opening its widget.
    /// </summary>
    [Parameter]
    public IReadOnlyList<ValidationIssue> Problems { get; set; } = [];

    /// <summary>Gets or sets the run's steps in order, for the timeline (R3.5).</summary>
    [Parameter]
    public IReadOnlyList<TimelineEntry> Timeline { get; set; } = [];

    /// <summary>Gets or sets whether the run reached the trace cap (R3.4).</summary>
    [Parameter]
    public bool TraceCapped { get; set; }

    /// <summary>Gets or sets a widget's label by id.</summary>
    [Parameter]
    public Func<string, string> LabelOf { get; set; } = id => id;

    /// <summary>Gets or sets what to call a part of a frame by its position: <c>item 3</c>, or <c>task 2</c> for a helper's.</summary>
    [Parameter]
    public Func<int, string> PlaceOf { get; set; } = index => IterationState.PlaceText(index, isTask: false);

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

    private bool CanPause => IsRunning && Started && !IsPaused && !Waiting && Queued is null;

    private string StateText => Paused switch
    {
        { } paused => PausedText(paused, LabelOf, PlaceOf),
        _ when Waiting => "Waiting for your answer.",
        _ when IsRunning && Queued is not null => "Waiting for a place.",
        _ when IsRunning => "Running.",
        _ => IdleText(Problems.Count),
    };

    private bool ShowProblems => !IsRunning && !IsPaused && Problems.Count > 0;

    /// <summary>What the terminal says while nothing runs: whether there are open problems, and how many.</summary>
    /// <param name="problems">How many open problems the workflow has.</param>
    /// <returns>Such as <c>Not running. 2 open problems.</c></returns>
    public static string IdleText(int problems) => problems switch
    {
        0 => "Not running.",
        1 => "Not running. 1 open problem.",
        _ => $"Not running. {problems} open problems.",
    };

    /// <summary>The open problems as terminal lines: the level of each issue, its widget's name, its code, message and advice.</summary>
    /// <param name="problems">The open problems.</param>
    /// <param name="labelOf">A widget's label by id.</param>
    /// <returns>One line per problem.</returns>
    public static IReadOnlyList<ConsoleEntry> ProblemLines(IReadOnlyList<ValidationIssue> problems, Func<string, string> labelOf)
    {
        ArgumentNullException.ThrowIfNull(problems);
        ArgumentNullException.ThrowIfNull(labelOf);
        return [.. problems.Select((item, index) => new ConsoleEntry(
            index + 1,
            item.Target?.WidgetId,
            RunMonitor.LevelOf(item.Severity),
            (item.Target?.WidgetId is { } widget ? labelOf(widget) + ": " : string.Empty) + RunMonitor.IssueLine(item))
        {
            Kind = LineKind.Issue,
            Target = item.Target,
            Fix = item.Fix,
        })];
    }

    /// <summary>Where a paused run waits, in words: before a widget or at one of its checkpoints, and in which item.</summary>
    /// <param name="paused">The pause.</param>
    /// <param name="labelOf">A widget's label by id.</param>
    /// <param name="placeOf">What to call the part of the frame it is in, by its position.</param>
    /// <returns>Such as <c>Paused before LLM Chat.</c></returns>
    public static string PausedText(RunPaused paused, Func<string, string> labelOf, Func<int, string> placeOf)
    {
        ArgumentNullException.ThrowIfNull(paused);
        ArgumentNullException.ThrowIfNull(labelOf);
        ArgumentNullException.ThrowIfNull(placeOf);
        var where = paused.Breakpoint == WidgetBase.BreakpointBefore
            ? $"Paused before {labelOf(paused.WidgetId)}"
            : $"Paused in {labelOf(paused.WidgetId)} at \"{paused.Breakpoint}\"";
        return paused.Item is { } item ? $"{where}, {placeOf(item)}." : where + ".";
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
