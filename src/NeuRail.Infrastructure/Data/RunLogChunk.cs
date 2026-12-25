namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A stretch of a running run's log (R8.12): some of its events in order, appended while the run runs so that what
/// happened survives the server stopping. The events are in the form a run's record keeps them, which the engine has
/// already redacted and where a question's inputs are names only. When the run ends its chunks are folded into its
/// record (<see cref="RunRecord.Events"/>) and removed.
/// </summary>
public sealed class RunLogChunk : IWorkspaceOwned
{
    /// <summary>The chunk's id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The run the events belong to.</summary>
    public Guid RunId { get; set; }

    /// <summary>The position of the chunk's first event in its run, from 1.</summary>
    public int First { get; set; }

    /// <summary>How many events the chunk holds.</summary>
    public int Count { get; set; }

    /// <summary>The events as a JSON array.</summary>
    public required string Events { get; set; }
}
