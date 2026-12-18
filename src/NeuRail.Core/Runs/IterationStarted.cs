namespace NeuRail.Core.Runs;

/// <summary>
/// A frame has started one item (DEC-074): the events up to the matching <see cref="IterationCompleted"/> belong to
/// that item, such as one pass of a For Each. A debugger can pause here to step into the item.
/// </summary>
/// <param name="FrameId">The frame's id in the workflow.</param>
/// <param name="Index">The item's position in the list, from 0.</param>
public sealed record IterationStarted(string FrameId, int Index) : RunEvent;
