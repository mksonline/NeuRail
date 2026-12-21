using System.Text.Json.Serialization;

namespace NeuRail.Core.Runs;

/// <summary>A widget has finished successfully.</summary>
/// <param name="WidgetId">The widget instance id.</param>
/// <param name="Outputs">A text preview of each output the widget set, in port order.</param>
/// <param name="ElapsedMilliseconds">How long the widget ran; for a cached step, how long the lookup took.</param>
public sealed record WidgetSucceeded(string WidgetId, IReadOnlyList<OutputPreview> Outputs, long ElapsedMilliseconds) : RunEvent
{
    /// <summary>A preview of each value the widget received, in link order (R1.53's Step tab).</summary>
    public IReadOnlyList<InputPreview> Inputs { get; init; } = [];

    /// <summary>The parameters the engine bound to the widget's queries, in order (C4); empty for a widget without fills in a query.</summary>
    public IReadOnlyList<ParameterPreview> Parameters { get; init; } = [];

    /// <summary>Whether the outputs came from the step cache instead of running the widget (DEC-044).</summary>
    public bool FromCache { get; init; }

    /// <summary>The model tokens it used (DEC-091); <see langword="null"/> when it called no model or came from the cache.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ModelUsage? Usage { get; init; }

    /// <summary>Why it ran or was reused (DEC-091); <see langword="null"/> in runs stored before it was recorded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StepWhy? Why { get; init; }
}
