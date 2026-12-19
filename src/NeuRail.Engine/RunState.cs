using NeuRail.Core.Runs;

namespace NeuRail.Engine;

/// <summary>What one run keeps while it goes through its widgets.</summary>
/// <param name="runId">The run's id.</param>
/// <param name="workspaceId">The workspace that owns the workflow.</param>
/// <param name="options">How the run goes.</param>
/// <param name="outputs">The output values so far, by widget id and port id.</param>
/// <param name="references">The run's variables, references and known secrets.</param>
/// <param name="services">The services widgets get.</param>
/// <param name="timeoutSeconds">The time each widget may take.</param>
internal sealed class RunState(
    string runId,
    string workspaceId,
    RunOptions options,
    Dictionary<(string WidgetId, string PortId), object> outputs,
    RunReferences references,
    RunServices services,
    int timeoutSeconds)
{
    public string RunId { get; } = runId;

    public string WorkspaceId { get; } = workspaceId;

    public RunOptions Options { get; } = options;

    public Dictionary<(string WidgetId, string PortId), object> Outputs { get; } = outputs;

    public RunReferences References { get; } = references;

    public RunServices Services { get; } = services;

    public int TimeoutSeconds { get; } = timeoutSeconds;

    /// <summary>Widgets that failed or were skipped as blocked: what needs them is blocked too.</summary>
    public HashSet<string> Stopped { get; } = new(StringComparer.Ordinal);

    /// <summary>Widgets skipped as not taken (DEC-074): links from them are not taken.</summary>
    public HashSet<string> NotTaken { get; } = new(StringComparer.Ordinal);

    /// <summary>How the run ends if it gets to the end: a failure that every input after it absorbs doesn't fail it; a blocked widget does.</summary>
    public RunStatus Status { get; private set; } = RunStatus.Succeeded;

    /// <summary>Set when the run must stop now, failed or cancelled.</summary>
    public RunStatus? End { get; set; }

    /// <summary>Whether a widget of the current frame item failed or was blocked.</summary>
    public bool ItemFailed { get; set; }

    /// <summary>The current frame item, for the step cache key; <see langword="null"/> outside a frame.</summary>
    public string? LoopKey { get; set; }

    /// <summary>How many widgets have started, counting frame members once per item (FCH4009).</summary>
    public long WidgetRuns { get; set; }

    /// <summary>How many trace entries the run has reported (DEC-070), up to one past the cap.</summary>
    public int Traces { get; set; }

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
