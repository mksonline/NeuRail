using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Reads a run's log from a position (R8.13, R8.14): one reader for a run that waits or runs and for one that is over.
/// A live run is read from its feed, and only by the person who started it, because live events hold a question's
/// inputs whole; it gives what the reader missed, then each event as it comes, and ends when the run is stored. A run
/// that is over is read from its record, by anyone in its workspace, as Executions reads it. Positions count a run's
/// events from 1 and are the same in both.
/// </summary>
/// <param name="db">The database, scoped to the caller's workspace.</param>
/// <param name="queue">The runs that wait or run.</param>
internal sealed class RunLog(NeuRailDbContext db, RunQueue queue)
{
    /// <summary>Opens a run's log for a caller.</summary>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run's id, in either form of a GUID.</param>
    /// <param name="after">The position of the last event the caller has; 0 for all.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>
    /// The events after that position. <see cref="RunLogReading.Missing"/> when the caller has no such run: an unknown
    /// id, another workspace's run, or a run that still waits or runs and was started by someone else.
    /// <see cref="RunLogReading.Busy"/> when a live run already has all its readers.
    /// </returns>
    public async Task<RunLogReading> OpenAsync(string userId, string runId, int after, CancellationToken cancellationToken)
    {
        if (db.CurrentWorkspaceId is not { } workspaceId || !Guid.TryParse(runId, out var id))
        {
            return RunLogReading.Missing;
        }

        if (queue.Find(workspaceId, userId, runId) is { } live)
        {
            return live.Feed.Reserve() is { } place ? new RunLogReading(reading => live.Feed.ReadAsync(after, reading), place) : RunLogReading.Busy;
        }

        var record = await db.Runs.AsNoTracking()
            .Where(run => run.Id == id && !RunHistory.Live.Contains(run.Status))
            .Select(run => new { run.Events, run.EventCount, run.Status })
            .FirstOrDefaultAsync(cancellationToken);
        return record is null
            ? RunLogReading.Missing
            : new RunLogReading(reading => Replay(record.Events, record.EventCount, after, record.Status == RunRecordStatus.Interrupted, reading), null);
    }

    /// <summary>The caller's newest run of a workflow that still waits or runs, so a reloaded editor finds it (R8.13).</summary>
    /// <param name="userId">The caller.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <returns>The run, or <see langword="null"/>.</returns>
    public RunJob? Active(string userId, Guid projectId, string workflowId) =>
        db.CurrentWorkspaceId is { } workspaceId
            ? queue.Live()
                .Where(job => job.WorkspaceId == workspaceId && job.ProjectId == projectId
                    && string.Equals(job.Actor.UserId, userId, StringComparison.Ordinal)
                    && string.Equals(job.Workflow.Id, workflowId, StringComparison.Ordinal))
                .OrderByDescending(job => job.StartedAt)
                .FirstOrDefault()
            : null;

    // A stored run's events have their positions when all of them were kept. A run too large to keep whole holds only
    // how it ended: that event is the run's last position. A run the server stopped with may have had more events in
    // memory than its log kept (R8.15): a reader who is at or past the end of what was kept still hears how it ended,
    // one position on from where the reader is.
    private static async IAsyncEnumerable<RunLogEntry> Replay(
        string json, int count, int after, bool interrupted, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        var events = RunHistory.ReadEvents(json);
        var offset = Math.Max(count, events.Count) - events.Count;
        if (interrupted && events.Count > 0 && after >= offset + events.Count && events[^1] is RunCompleted end)
        {
            yield return new RunLogEntry(after + 1, end);
            yield break;
        }

        for (var index = 0; index < events.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (offset + index + 1 > after)
            {
                yield return new RunLogEntry(offset + index + 1, events[index]);
            }
        }
    }
}

/// <summary>A run's log, opened for one caller.</summary>
/// <param name="Read">Reads the events; <see langword="null"/> when the log wasn't opened.</param>
/// <param name="Place">The reader's place at a live run's feed, to free when the reading ends; none for a stored run.</param>
internal sealed record RunLogReading(Func<CancellationToken, IAsyncEnumerable<RunLogEntry>>? Read, IDisposable? Place)
{
    /// <summary>The caller has no such run.</summary>
    public static RunLogReading Missing { get; } = new(null, null);

    /// <summary>The run is the caller's and live, and already has all its readers.</summary>
    public static RunLogReading Busy { get; } = new(null, null) { IsBusy = true };

    /// <summary>Whether the log wasn't opened because the run has all its readers.</summary>
    public bool IsBusy { get; private init; }
}
