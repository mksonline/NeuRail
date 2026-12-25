using System.Threading.Channels;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>What one run keeps while it goes through its widgets.</summary>
/// <param name="runId">The run's id.</param>
/// <param name="workspaceId">The workspace that owns the workflow.</param>
/// <param name="options">How the run goes.</param>
/// <param name="outputs">The output values so far, by widget id and port id.</param>
/// <param name="references">The run's variables, references and known secrets.</param>
/// <param name="services">The services widgets get.</param>
internal sealed class RunState(
    string runId,
    string workspaceId,
    RunOptions options,
    Dictionary<(string WidgetId, string PortId), object> outputs,
    RunReferences references,
    RunServices services)
{
    public string RunId { get; } = runId;

    public string WorkspaceId { get; } = workspaceId;

    public RunOptions Options { get; } = options;

    public Dictionary<(string WidgetId, string PortId), object> Outputs { get; } = outputs;

    public RunReferences References { get; } = references;

    public RunServices Services { get; } = services;

    /// <summary>The bytes of artifacts the run may still keep (DEC-092).</summary>
    public RunArtifactBudget ArtifactBudget { get; init; } = new(0);

    /// <summary>The widgets the run's pins stand in for, with their pinned outputs by port (DEC-091).</summary>
    public IReadOnlyDictionary<string, Dictionary<string, object>> Pinned { get; init; } = new Dictionary<string, Dictionary<string, object>>();

    /// <summary>Widgets that failed or were skipped as blocked: what needs them is blocked too.</summary>
    public HashSet<string> Stopped { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Each step's label (DEC-099): the highest of its stores' and its upstream steps' labels, for the steps it links
    /// into. Steps without a known label aren't listed.
    /// </summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, Core.Data.Sensitivity> Labels { get; } = new(StringComparer.Ordinal);

    /// <summary>Widgets skipped as not taken (DEC-074): links from them are not taken.</summary>
    public HashSet<string> NotTaken { get; } = new(StringComparer.Ordinal);

    /// <summary>How the run ends if it gets to the end: a failure that every input after it absorbs doesn't fail it; a blocked widget does.</summary>
    public RunStatus Status { get; private set; } = RunStatus.Succeeded;

    /// <summary>Set when the run must stop now, failed or cancelled.</summary>
    public RunStatus? End { get; set; }

    /// <summary>The budget the helper that runs now shares with its frame's owner (DEC-145), or <see langword="null"/>.</summary>
    public Core.Widgets.CallBudget? HelperBudget { get; set; }

    /// <summary>Whether a widget of the current frame item failed or was blocked.</summary>
    public bool ItemFailed { get; set; }

    /// <summary>The current frame item, for the step cache key; <see langword="null"/> outside a frame.</summary>
    public string? LoopKey { get; set; }

    /// <summary>How many widgets have started, counting frame members once per item (FCH4009).</summary>
    public long WidgetRuns { get; set; }

    /// <summary>How many trace entries the run has reported (DEC-070), up to one past the cap.</summary>
    public int Traces { get; private set; }

    /// <summary>The current frame item's position, for <see cref="RunPaused.Item"/>; <see langword="null"/> outside a frame.</summary>
    public int? ItemIndex { get; set; }

    /// <summary>The run's control (DEC-081), or <see langword="null"/> when it never pauses.</summary>
    public RunControl? Control => Options.Control;

    /// <summary>
    /// Where the running step sends events as they happen (DEC-081): its trace entries and its pauses inside the widget.
    /// The runner reads them while the step runs; <see langword="null"/> between steps, when such events are dropped. While
    /// an owner calls a helper (DEC-145) this is the helper's; its events go on into the owner's.
    /// </summary>
    public ChannelWriter<RunEvent>? Live { get; set; }

    /// <summary>
    /// Reports a trace entry live, until the run has <see cref="TraceEntry.MaxPerRun"/>; then one warning, then none.
    /// </summary>
    /// <param name="widgetId">The widget that raised it.</param>
    /// <param name="entry">The entry, limited and redacted.</param>
    public void Trace(string widgetId, TraceEntry entry)
    {
        if (Live is not { } live || Traces > TraceEntry.MaxPerRun)
        {
            return;
        }

        Traces++;
        live.TryWrite(Traces <= TraceEntry.MaxPerRun
            ? new TraceRaised(widgetId, entry)
            : new TraceRaised(widgetId, TraceEntry.Create(TraceKind.Warning, $"The trace stopped at {TraceEntry.MaxPerRun:N0} entries; the run goes on without it.")));
    }

    /// <summary>
    /// Takes what a step gave (AR-F23): its outputs, for the widgets linked from it, and its label. The one place a
    /// step's result is written into the run; the runner calls it on its own path, after the step's live events.
    /// </summary>
    /// <param name="widget">The widget whose step it is.</param>
    /// <param name="result">What the step gave.</param>
    public void Take(AnalyzedWidget widget, StepResult result)
    {
        foreach (var (port, value) in result.Outputs)
        {
            Outputs[(widget.Id, port)] = value;
        }

        StepLabels.Set(widget, this, result.Label);
    }

    /// <summary>A widget was blocked: the run fails at the end, or, inside a frame, the item fails.</summary>
    /// <param name="frame">The frame the widget is in, or <see langword="null"/>.</param>
    public void Fail(FrameInfo? frame)
    {
        if (frame is null)
        {
            Status = RunStatus.Failed;
        }
        else
        {
            ItemFailed = true;
        }
    }

    /// <summary>A widget failed and nothing continues without it: the run stops now, or, inside a frame, the item fails.</summary>
    /// <param name="frame">The frame the widget is in, or <see langword="null"/>.</param>
    public void Stop(FrameInfo? frame)
    {
        if (frame is null)
        {
            End = RunStatus.Failed;
        }
        else
        {
            ItemFailed = true;
        }
    }
}
