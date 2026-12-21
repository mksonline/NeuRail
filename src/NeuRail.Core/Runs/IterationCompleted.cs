namespace NeuRail.Core.Runs;

/// <summary>A frame has finished one item, which <see cref="IterationStarted"/> began (DEC-074).</summary>
/// <param name="FrameId">The frame's id in the workflow.</param>
/// <param name="Index">The item's position in the list, from 0.</param>
/// <param name="Status">
/// <see cref="RunStatus.Succeeded"/> when every widget of the item ran or was not taken, <see cref="RunStatus.Failed"/>
/// when one failed, <see cref="RunStatus.Cancelled"/> when the run was cancelled during it.
/// </param>
public sealed record IterationCompleted(string FrameId, int Index, RunStatus Status) : RunEvent;
