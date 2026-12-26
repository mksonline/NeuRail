using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;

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

    /// <summary>
    /// The seconds a widget of one type may run, by type id, such as 900 for <c>flowchemy.agent</c> (DEC-143). A type named
    /// here uses its number, longer or shorter, in place of <see cref="WidgetTimeoutSeconds"/> and
    /// <see cref="ToolLoopTimeoutSeconds"/>. None by default. The dictionary decides whether casing counts.
    /// </summary>
    public IReadOnlyDictionary<string, int> WidgetTimeouts { get; init; } = ReadOnlyDictionary<string, int>.Empty;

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

    /// <summary>
    /// The server's time limit of one step, the only place that chooses it: the widget type's own number, else the time
    /// of a loop when its model may call tools it lists or helpers in its frame (whose own time doesn't count), else the time of any widget. A project's time can only lower it.
    /// </summary>
    /// <param name="descriptor">The step's widget.</param>
    /// <param name="properties">The step's property values.</param>
    /// <param name="agents">The project's agents: one the step names may call tools too.</param>
    /// <param name="linked">The names of the agents that reach the step by link (DEC-173): one of them may call tools as well.</param>
    /// <returns>The limit in seconds.</returns>
    internal int TimeoutSecondsOf(WidgetDescriptor descriptor, JsonObject? properties, IReadOnlyList<Core.Model.AgentDefinition>? agents = null, IReadOnlyList<string>? linked = null) =>
        WidgetTimeouts.TryGetValue(descriptor.TypeId, out var own) ? own
        : descriptor.MayAsk(properties, agents) || descriptor.Frame is { CallsHelpers: true } || (linked ?? []).Any(name => Core.Model.AgentDefinition.Find(agents, name) is { HasTools: true })
            ? Math.Max(ToolLoopTimeoutSeconds, WidgetTimeoutSeconds)
            : WidgetTimeoutSeconds;

    /// <summary>Refuses a time limit of a widget type that no step could keep.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A limit in <see cref="WidgetTimeouts"/> is below 1.</exception>
    internal void CheckWidgetTimeouts()
    {
        foreach (var (type, seconds) in WidgetTimeouts)
        {
            if (seconds < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(WidgetTimeouts), seconds, $"Flowchemy:Limits:WidgetTimeouts gives \"{type}\" {seconds} seconds. Write a whole number of seconds, at least 1, or remove the line.");
            }
        }
    }
}
