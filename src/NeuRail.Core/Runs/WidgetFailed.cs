using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>A widget has failed, which stops the run. Unexpected failures carry a generic message with a reference.</summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Message">What happened, written for the user.</param>
/// <param name="Recommendation">What the user can do about it, when there is something to do.</param>
public sealed record WidgetFailed(string WidgetId, string Message, string? Recommendation) : RunEvent
{
    /// <summary>
    /// The failure's issue code (R4.15, DEC-118): the widget's own (<c>WidgetException.Code</c>), the engine's for a
    /// refusal, or <c>FCH6012</c> for a failure without one. <see langword="null"/> only in runs stored before codes
    /// existed, which read as <c>FCH6012</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }

    /// <summary>
    /// The property the failure is about, by id (R7.12, DEC-149), so a click opens its field: one whose reference,
    /// expression or value the engine refused. <see langword="null"/> when it is about the step as a whole, and in runs
    /// stored before it existed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Property { get; init; }

    /// <summary>The model tokens it used before it failed (DEC-091); <see langword="null"/> when it called no model.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ModelUsage? Usage { get; init; }

    /// <summary>Why it ran (DEC-091); <see langword="null"/> when it failed before its step was prepared.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StepWhy? Why { get; init; }
}
