using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>A paused run goes on, or ends (DEC-081): the answer to the <see cref="RunPaused"/> before it.</summary>
/// <param name="WidgetId">The widget it waited at.</param>
/// <param name="How">What ended the pause.</param>
public sealed record RunResumed(string WidgetId, ResumeKind How) : RunEvent;

/// <summary>What ended a pause.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResumeKind>))]
public enum ResumeKind
{
    /// <summary>Run on to the next breakpoint.</summary>
    [JsonStringEnumMemberName("continue")]
    Continue,

    /// <summary>Run the widget and stop before the next one, or at a breakpoint inside it.</summary>
    [JsonStringEnumMemberName("stepOver")]
    StepOver,

    /// <summary>Stop at the next checkpoint inside the widget, or before the next widget.</summary>
    [JsonStringEnumMemberName("stepInto")]
    StepInto,

    /// <summary>The user stopped the run; it ends cancelled.</summary>
    [JsonStringEnumMemberName("stop")]
    Stop,

    /// <summary>Nobody stepped, continued or stopped within the pause limit; the run ends cancelled.</summary>
    [JsonStringEnumMemberName("timedOut")]
    TimedOut,
}
