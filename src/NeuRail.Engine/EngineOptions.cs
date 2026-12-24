namespace NeuRail.Engine;

/// <summary>
/// The engine's limits. Property names match the configuration keys under <c>Flowchemy:Limits</c>
/// (<c>docs/ARCHITECTURE.md</c> §7), so a host can bind them directly.
/// </summary>
public sealed record EngineOptions
{
    /// <summary>The most widgets one run may have (FCH4007 beyond it); 200 by default.</summary>
    public int MaxWidgetsPerRun { get; init; } = 200;

    /// <summary>How long one widget may run before it fails with a timeout; 120 seconds by default.</summary>
    public int WidgetTimeoutSeconds { get; init; } = 120;

    /// <summary>
    /// How long one widget may run when its model may call the tools it lists (R7.5), which asks the model again after
    /// every call; 600 seconds by default (DEC-142). The larger of this and <see cref="WidgetTimeoutSeconds"/> counts.
    /// </summary>
    public int ToolLoopTimeoutSeconds { get; init; } = 600;

    /// <summary>The most characters of an output shown in its run preview; 1000 by default.</summary>
    public int MaxPreviewLength { get; init; } = 1000;

    /// <summary>The most characters one output may have as text (the output-size quota, DEC-044); 1,000,000 by default.</summary>
    public int MaxOutputCharacters { get; init; } = 1_000_000;

    /// <summary>How many steps the step cache keeps across all workspaces, oldest dropped first; 500 by default.</summary>
    public int StepCacheSize { get; init; } = 500;

    /// <summary>How long a cached step stays usable; 30 minutes by default.</summary>
    public int StepCacheMinutes { get; init; } = 30;

    /// <summary>A step that takes at least this long gets a recommendation (FCH6001); 30 seconds by default.</summary>
    public int SlowStepSeconds { get; init; } = 30;

    /// <summary>The most items one frame, such as a For Each, may run in a run (FCH4009 beyond it); 1,000 by default.</summary>
    public int MaxItemsPerFrame { get; init; } = 1000;

    /// <summary>
    /// The most widget runs one run may have, counting each widget inside a frame once per item (FCH4009 beyond it);
    /// 10,000 by default.
    /// </summary>
    public int MaxWidgetRunsPerRun { get; init; } = 10_000;

    /// <summary>
    /// How long a run may wait at one breakpoint before it is stopped (DEC-081, owner decision Q2), and for one answer to
    /// a widget's question before it counts as a no (DEC-141); 15 minutes by default. A paused run holds a request and maybe a connection or a model call open.
    /// </summary>
    public int PauseLimitMinutes { get; init; } = 15;

    /// <summary>
    /// The most bytes of artifacts one run may keep (DEC-092, spec §11); 1 GB by default. Past it, a widget's
    /// <c>PutAsync</c> keeps nothing and the widget goes on with what it made.
    /// </summary>
    public long MaxArtifactBytesPerRun { get; init; } = 1L << 30;
}
