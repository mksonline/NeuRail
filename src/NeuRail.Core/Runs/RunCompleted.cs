using NeuRail.Core.Validation;

namespace NeuRail.Core.Runs;

/// <summary>The run has ended. Always the last event of a run.</summary>
/// <param name="Status">How the run ended.</param>
/// <param name="Issues">
/// What the checks before the run found: the errors that stopped it from starting, or the warnings it ran with. A
/// widget failure is reported by <see cref="WidgetFailed"/> instead.
/// </param>
/// <param name="ElapsedMilliseconds">How long the run took.</param>
public sealed record RunCompleted(RunStatus Status, IReadOnlyList<ValidationIssue> Issues, long ElapsedMilliseconds) : RunEvent;
