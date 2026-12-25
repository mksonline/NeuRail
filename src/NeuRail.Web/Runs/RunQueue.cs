using System.Collections.Concurrent;
using System.Threading.Channels;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Runs;

/// <summary>
/// The runs that wait or run on this server (R8.8, R8.9): accepted requests wait here for the <see cref="RunWorker"/>,
/// and each stays findable until it is stored, so its starter can follow or stop it (R8.11). A run is found only by
/// its workspace, the person who started it and its id: run ids aren't secrets, so anyone else finds nothing. The
/// queue is in memory: a run the server stops with is marked so in its record, not run again.
/// </summary>
/// <param name="limits">How many live runs one user may have.</param>
internal sealed class RunQueue(NeuRailLimits limits)
{
    private readonly Channel<RunJob> _waiting = Channel.CreateUnbounded<RunJob>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<Guid, RunJob> _live = new();
    private readonly Lock _lock = new();

    /// <summary>The accepted runs, for the worker.</summary>
    public ChannelReader<RunJob> Waiting => _waiting.Reader;

    /// <summary>How many runs wait or run.</summary>
    public int Count => _live.Count;

    /// <summary>
    /// Holds a place for a run among its starter's live runs. A user has at most
    /// <see cref="NeuRailLimits.MaxLiveRunsPerUser"/>: a run no longer ends with its page, so nothing else bounds them.
    /// </summary>
    /// <param name="job">The run.</param>
    /// <returns>Whether there was a place.</returns>
    public bool TryHold(RunJob job)
    {
        lock (_lock)
        {
            var held = _live.Values.Count(live => live.WorkspaceId == job.WorkspaceId && string.Equals(live.Actor.UserId, job.Actor.UserId, StringComparison.Ordinal));
            return held < limits.MaxLiveRunsPerUser && _live.TryAdd(job.Id, job);
        }
    }

    /// <summary>Hands a held run to the worker. Call it once the request is saved.</summary>
    /// <param name="job">The run.</param>
    public void Enqueue(RunJob job) => _waiting.Writer.TryWrite(job);

    /// <summary>Lets a run go: it is stored, or it was never saved. Its feed ends and what it held is freed.</summary>
    /// <param name="job">The run.</param>
    public void Release(RunJob job)
    {
        _live.TryRemove(job.Id, out _);
        job.Feed.Complete();
        job.Dispose();
    }

    /// <summary>Finds a live run for the person who started it.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run's id, in either form of a GUID.</param>
    /// <returns>The run, or <see langword="null"/> for anyone else and for a run that is over.</returns>
    public RunJob? Find(Guid workspaceId, string userId, string runId) =>
        Guid.TryParse(runId, out var id) && _live.TryGetValue(id, out var job) && job.WorkspaceId == workspaceId && string.Equals(job.Actor.UserId, userId, StringComparison.Ordinal)
            ? job
            : null;

    /// <summary>The runs that wait or run, for the server's shutdown.</summary>
    /// <returns>A snapshot.</returns>
    public IReadOnlyList<RunJob> Live() => [.. _live.Values];

    /// <summary>
    /// Stops every run of a project that waits or runs, and waits a short while for them to end: a deleted project's
    /// runs don't go on calling models and tools, or writing files into folders that were just removed.
    /// </summary>
    /// <param name="workspaceId">The project's workspace.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="wait">The longest to wait for the runs to end.</param>
    /// <returns>A task that completes when the runs have ended or the wait is over.</returns>
    public async Task StopProjectAsync(Guid workspaceId, Guid projectId, TimeSpan wait)
    {
        var stopped = _live.Values.Where(job => job.WorkspaceId == workspaceId && job.ProjectId == projectId).ToList();
        foreach (var job in stopped)
        {
            job.Stop();
        }

        if (stopped.Count > 0)
        {
            await Task.WhenAny(Task.WhenAll(stopped.Select(job => job.Feed.Completion)), Task.Delay(wait)).ConfigureAwait(false);
        }
    }
}
