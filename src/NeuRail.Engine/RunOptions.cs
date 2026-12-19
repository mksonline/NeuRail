namespace NeuRail.Engine;

/// <summary>How one run goes (R1.53): whether it may reuse cached steps, and whether it runs only one step.</summary>
public sealed record RunOptions
{
    /// <summary>The options of an ordinary run: every widget, cached steps reused.</summary>
    public static RunOptions Default { get; } = new();

    /// <summary>
    /// Whether a widget whose type, version, properties and inputs match a cached step takes that step's outputs
    /// instead of running (DEC-044). Results are cached either way, so a later run can reuse them.
    /// </summary>
    public bool UseCache { get; init; } = true;

    /// <summary>
    /// "Run this step": the id of the one widget to run again. Only it and the widgets it depends on run; those come
    /// from the cache when they can, and the target itself always runs. <see langword="null"/> runs every widget.
    /// </summary>
    public string? TargetWidgetId { get; init; }

    /// <summary>
    /// The time each widget may take, in seconds, from the project's Configuration; never more than
    /// <see cref="EngineOptions.WidgetTimeoutSeconds"/>, which applies when <see langword="null"/>.
    /// </summary>
    public int? WidgetTimeoutSeconds { get; init; }

    /// <summary>
    /// The run inputs the run panel collected for Start widgets (R2.15, DEC-074), by name; widgets read them through
    /// <see cref="Core.Services.IRunInputs"/>. The caller checks them first (names, lengths, no references). Empty by default.
    /// </summary>
    public IReadOnlyDictionary<string, string> Inputs { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Pauses the run at its widgets' breakpoints and lets one controller step it (DEC-081). <see langword="null"/>, the
    /// default, never pauses: runs nobody watches go straight through. A widget with a breakpoint skips the step cache
    /// while a control is attached, so its checkpoints are reached.
    /// </summary>
    public RunControl? Control { get; init; }
}
