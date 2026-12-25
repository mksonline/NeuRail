using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Web.Runs;

/// <summary>The one map between how a run ended (<see cref="RunStatus"/>) and how its record says so (<see cref="RunRecordStatus"/>).</summary>
internal static class RunStatuses
{
    /// <summary>The stored status of a run that ended; a run without an end, such as one whose stream broke, counts as cancelled.</summary>
    /// <param name="status">How the run ended, or <see langword="null"/> when it never said.</param>
    /// <returns>The record's status.</returns>
    public static RunRecordStatus ToRecord(RunStatus? status) => status switch
    {
        RunStatus.Succeeded => RunRecordStatus.Succeeded,
        RunStatus.Failed => RunRecordStatus.Failed,
        _ => RunRecordStatus.Cancelled,
    };

    /// <summary>How a stored run ended, as the browser reads it.</summary>
    /// <param name="status">The record's status.</param>
    /// <returns>The run status.</returns>
    public static RunStatus ToRun(RunRecordStatus status) => status switch
    {
        RunRecordStatus.Succeeded => RunStatus.Succeeded,
        RunRecordStatus.Failed => RunStatus.Failed,
        _ => RunStatus.Cancelled,
    };
}
