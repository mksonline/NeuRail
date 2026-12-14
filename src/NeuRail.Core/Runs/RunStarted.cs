namespace NeuRail.Core.Runs;

/// <summary>The run has started. Always the first event of a run.</summary>
/// <param name="RunId">The run's id.</param>
/// <param name="WorkflowId">The id of the workflow being run.</param>
public sealed record RunStarted(string RunId, string WorkflowId) : RunEvent;
