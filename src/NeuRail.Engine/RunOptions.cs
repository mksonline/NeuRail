using NeuRail.Core.Runs;

namespace NeuRail.Engine;

/// <summary>How one run goes (R1.53): whether it may reuse cached steps, and whether it runs only one step.</summary>
public sealed record RunOptions
{
    /// <summary>The options of an ordinary run: every widget, cached steps reused.</summary>
    public static RunOptions Default { get; } = new();

    /// <summary>
    /// Whether a widget whose type, version, properties and inputs match a cached step takes that step's outputs
    /// instead of running (DEC-044). Results are cached either way, so a later run can reuse them. Off, nothing is
    /// reused: a step's kept artifacts are rebuilt too (DEC-107), and what it keeps then is current.
    /// </summary>
    public bool UseCache { get; init; } = true;

    /// <summary>
    /// "Run this step" or "Run to here": the id of the widget to run up to. Only it and the widgets it depends on run;
    /// those come from the cache when they can. <see cref="TargetMode"/> says whether the target itself always runs.
    /// <see langword="null"/> runs every widget.
    /// </summary>
    public string? TargetWidgetId { get; init; }

    /// <summary>How <see cref="TargetWidgetId"/> is run (DEC-091): <see cref="RunTargetMode.RunThisStep"/> by default.</summary>
    public RunTargetMode TargetMode { get; init; } = RunTargetMode.RunThisStep;

    /// <summary>
    /// Where the run's workflow lives, such as its project and workflow ids, so <i>Why did this run?</i> compares a
    /// widget only with its own last step (widget ids repeat across projects). Empty by default.
    /// </summary>
    public string Scope { get; init; } = string.Empty;

    /// <summary>
    /// Sample data pinned on output ports (R3.24, DEC-091): a widget whose linked outputs are all pinned doesn't run, and
    /// the widgets that only feed it are left out. Only editor runs with <i>Use pins</i> on pass any; empty by default.
    /// </summary>
    public IReadOnlyList<PortPin> Pins { get; init; } = [];

    /// <summary>
    /// The time each widget may take, in seconds, from the project's Configuration; never more than
    /// <see cref="EngineOptions.WidgetTimeoutSeconds"/>, which applies when <see langword="null"/>.
    /// </summary>
    public int? WidgetTimeoutSeconds { get; init; }

    /// <summary>
    /// The run inputs the run panel collected for Variables widgets (R2.15, DEC-074), by name; widgets read them through
    /// <see cref="Core.Services.IRunInputs"/>. The caller checks them first (names, lengths, no references). Empty by default.
    /// </summary>
    public IReadOnlyDictionary<string, string> Inputs { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The project's variables by name (R9.8, DEC-161), which every workflow of the project reads as <c>$var:Name</c>. They
    /// come before the workspace's and after what the run or the workflow sets. Empty by default.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProjectVariables { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The project's agents (R10.6, DEC-172), which a widget names and reads through
    /// <see cref="Core.Services.IProjectAgents"/>. The caller checks them first. Empty by default.
    /// </summary>
    public IReadOnlyList<Core.Model.AgentDefinition> Agents { get; init; } = [];

    /// <summary>
    /// Lets one person steer the run: it pauses at its widgets' breakpoints when <see cref="RunControl.StopsAtBreakpoints"/>
    /// says so (DEC-081), and carries the questions of widgets that ask before they act (DEC-141). <see langword="null"/>,
    /// the default, never pauses and has nobody to ask: runs nobody watches go straight through. A widget with a breakpoint
    /// skips the step cache while the run stops at breakpoints, so its checkpoints are reached.
    /// </summary>
    public RunControl? Control { get; init; }

    /// <summary>
    /// The run's id, when the caller gave the run its id before it started, as a host does that saves a run's request
    /// and queues it (R8.8): <see cref="Core.Runs.RunStarted"/> then carries this id. <see langword="null"/>, the
    /// default, lets the runner make one: 32 hex digits. An id has 1 to 64 characters, none of them white space.
    /// </summary>
    public string? RunId { get; init; }

    /// <summary>
    /// The project and workflow the run's widgets keep their artifacts under (DEC-092). <see langword="null"/>, the
    /// default, keeps none: widgets find nothing and do all their work, as in a test.
    /// </summary>
    public RunProject? Project { get; init; }

    /// <summary>
    /// Whether the run is a draft, a plan preview or a final (DEC-089); final by default. Callers set it through
    /// <see cref="RunModes.For"/>, so only the editor can ask for a draft.
    /// </summary>
    public RunMode Mode { get; init; }

    /// <summary>The sample a draft renders; <see langword="null"/> in a final run.</summary>
    public SampleOptions? Sample { get; init; }
}

/// <summary>How a run with a target widget treats the target (DEC-091).</summary>
public enum RunTargetMode
{
    /// <summary>"Run this step": the target always runs, even when its step is cached.</summary>
    RunThisStep,

    /// <summary>"Run to here": the run stops after the target, which comes from the cache like any other step.</summary>
    RunToHere,
}
