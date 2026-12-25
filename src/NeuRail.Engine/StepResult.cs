using NeuRail.Core.Data;

namespace NeuRail.Engine;

/// <summary>
/// What one step gave (AR-F23): how it ended, the values on its outputs and its label. It never changes once made, and
/// the step itself writes none of it into the run: the runner does, in one place (<see cref="RunState.Take"/>), between
/// the step's live events and the events of its outcome.
/// </summary>
/// <param name="Outcome">How the step ended, with the events to report.</param>
internal sealed record StepResult(WidgetOutcome Outcome)
{
    private static readonly IReadOnlyDictionary<string, object> None = new Dictionary<string, object>(StringComparer.Ordinal);

    /// <summary>
    /// The values on the widget's outputs, by port id: those it set, those of the cached step it was reused from, or its
    /// pins. A step that failed keeps what it had set, for inputs that continue without it.
    /// </summary>
    public IReadOnlyDictionary<string, object> Outputs { get; init; } = None;

    /// <summary>The step's label for the steps after it (DEC-099), or <see langword="null"/> when it leaves none.</summary>
    public Sensitivity? Label { get; init; }
}
