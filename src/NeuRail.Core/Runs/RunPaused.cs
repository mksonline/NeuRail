using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>
/// The run waits at a breakpoint (DEC-081): before a widget (<c>WidgetBase.BreakpointBefore</c>) or at one of its
/// checkpoints. Only a run started with a run control pauses; the next event for the run is <see cref="RunResumed"/>.
/// </summary>
/// <param name="WidgetId">The widget it waits at.</param>
/// <param name="Breakpoint">The breakpoint's name: <c>before</c> or a checkpoint's name, such as <c>before-query</c>.</param>
public sealed record RunPaused(string WidgetId, string Breakpoint) : RunEvent
{
    /// <summary>The frame item it waits in, from 0, such as one pass of a For Each; <see langword="null"/> outside a frame.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Item { get; init; }
}
