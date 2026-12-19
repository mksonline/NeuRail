using NeuRail.Core.Widgets;

namespace NeuRail.Core.Runs;

/// <summary>
/// A widget added a line to the run's trace (DEC-070): stored with the run, capped at <see cref="TraceEntry.MaxPerRun"/>
/// entries, and shown in the Step Inspector's Console until M12's Live Terminal.
/// </summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Entry">The entry, with secrets redacted.</param>
public sealed record TraceRaised(string WidgetId, TraceEntry Entry) : RunEvent;
