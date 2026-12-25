using System.Threading.Channels;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Runs;

/// <summary>
/// Every run that waits or runs on this server, and who goes next (R8.8, R8.17, DEC-156). An accepted request holds a
/// place here from before it is saved until its run is stored. A run starts when its starter, its workspace and the
/// server each have a place free among the runs that run; a run that may wait for a person (it stops at breakpoints,
/// or a widget of it may ask) also needs a place among those, which a paused run keeps. A run over a cap waits its
/// turn, first come first served, and a run that can't start never holds up one that can. A run is found only by its
/// workspace, the person who started it and its id: run ids aren't secrets, so anyone else finds nothing (R8.11,
/// R8.16). The queue is in memory: a run the server stops with is marked so in its record, not run again.
/// </summary>
/// <param name="limits">The caps.</param>
internal sealed class RunQueue(NeuRailLimits limits)
{
    private readonly Channel<RunJob> _ready = Channel.CreateUnbounded<RunJob>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Dictionary<Guid, RunJob> _live = [];
    private readonly List<RunJob> _waiting = [];
    private readonly Lock _lock = new();

    /// <summary>The runs whose turn it is, for the worker.</summary>
    public ChannelReader<RunJob> Ready => _ready.Reader;

    /// <summary>How many runs wait or run.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _live.Count;
            }
        }
    }

    /// <summary>
    /// Holds a place for a run while its request is saved. A user has at most
    /// <see cref="NeuRailLimits.MaxLiveRunsPerUser"/> runs waiting or running, and the server keeps at most
    /// <see cref="NeuRailLimits.MaxWaitingRuns"/> that haven't started: a run no longer ends with its page, so nothing
    /// else bounds them. Only a run that would join the line is refused for it: one that can start now is taken, so a
    /// line others filled never keeps a run from a free place (security review M31).
    /// </summary>
    /// <param name="job">The run.</param>
    /// <returns>Why there was no place, or <see langword="null"/> when the run holds one.</returns>
    public RunRefusal? TryHold(RunJob job)
    {
        lock (_lock)
        {
            if (_live.Values.Count(live => SameUser(live, job)) >= Math.Max(1, limits.MaxLiveRunsPerUser))
            {
                return RunRefusal.UserFull;
            }

            if (WaitOf(job) is not null
                && _live.Values.Count(live => live.Place is RunPlace.Held or RunPlace.Waiting) >= Math.Max(1, limits.MaxWaitingRuns))
            {
                return RunRefusal.ServerFull;
            }

            job.Place = RunPlace.Held;
            return _live.TryAdd(job.Id, job) ? null : RunRefusal.UserFull;
        }
    }

    /// <summary>Puts a held run in line. Call it once the request is saved. The run starts at once when it has a place.</summary>
    /// <param name="job">The run.</param>
    /// <returns>What the run waits for, or <see langword="null"/> when it started.</returns>
    public string? Enqueue(RunJob job)
    {
        lock (_lock)
        {
            if (job.Place != RunPlace.Held || !_live.ContainsKey(job.Id))
            {
                return null;
            }

            job.Place = RunPlace.Waiting;
            _waiting.Add(job);
            Dispatch();
            return job.Place == RunPlace.Waiting ? WaitOf(job) : null;
        }
    }

    /// <summary>Lets a run go: it is stored, or it was never saved. Its feed ends, what it held is freed, and the next runs start.</summary>
    /// <param name="job">The run.</param>
    public void Release(RunJob job)
    {
        lock (_lock)
        {
            _live.Remove(job.Id);
            _waiting.Remove(job);
            job.Place = RunPlace.Ending;
            Dispatch();
        }

        job.Feed.Complete();
        job.Dispose();
    }

    /// <summary>Finds a live run for the person who started it.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run's id, in either form of a GUID.</param>
    /// <returns>The run, or <see langword="null"/> for anyone else and for a run that is over.</returns>
    public RunJob? Find(Guid workspaceId, string userId, string runId)
    {
        if (!Guid.TryParse(runId, out var id))
        {
            return null;
        }

        lock (_lock)
        {
            return _live.TryGetValue(id, out var job) && job.WorkspaceId == workspaceId && string.Equals(job.Actor.UserId, userId, StringComparison.Ordinal)
                ? job
                : null;
        }
    }

    /// <summary>The runs that wait or run.</summary>
    /// <returns>A snapshot.</returns>
    public IReadOnlyList<RunJob> Live()
    {
        lock (_lock)
        {
            return [.. _live.Values];
        }
    }

    /// <summary>What a run waits for now.</summary>
    /// <param name="job">The run.</param>
    /// <returns>One of <see cref="RunWaits"/>, or <see langword="null"/> for a run that has started.</returns>
    public string? Waits(RunJob job)
    {
        lock (_lock)
        {
            return job.Place is RunPlace.Held or RunPlace.Waiting ? WaitOf(job) ?? RunWaits.Server : null;
        }
    }

    /// <summary>Where each live run of a workspace is, for Executions (R8.18).</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <returns>By run id: what a waiting run waits for, whether a running one waits for its starter, and who started it.</returns>
    public IReadOnlyDictionary<Guid, RunLive> States(Guid workspaceId)
    {
        lock (_lock)
        {
            return _live.Values.Where(job => job.WorkspaceId == workspaceId).ToDictionary(
                job => job.Id,
                job => new RunLive(
                    job.Place is RunPlace.Held or RunPlace.Waiting ? WaitOf(job) ?? RunWaits.Server : null,
                    job.Control is { Paused: not null } or { Asking: not null },
                    job.Actor.UserId));
        }
    }

    /// <summary>
    /// Stops a run (R8.11): a waiting run never starts and leaves the line at once, a running one ends as cancelled.
    /// </summary>
    /// <param name="job">The run.</param>
    /// <param name="interrupted">Whether the server stops it because it is shutting down.</param>
    public void Stop(RunJob job, bool interrupted = false)
    {
        job.Stop(interrupted);
        lock (_lock)
        {
            Dispatch();
        }
    }

    /// <summary>Stops every run that waits or runs, marked as cut short by the server (R8.15).</summary>
    public void StopAll()
    {
        // Stopping a run runs whatever waits on its token, the engine's and the widgets' own code: never under the
        // queue's lock, where it would hold up every start, stop and list (security review M31).
        foreach (var job in Live())
        {
            job.Stop(interrupted: true);
        }

        lock (_lock)
        {
            Dispatch();
        }
    }

    /// <summary>
    /// Asks a run that runs to wait at the next place it can (R8.16). A run that didn't hold a place among the runs that
    /// may wait for a person takes one first, and keeps it to its end; with none free it isn't paused.
    /// </summary>
    /// <param name="job">The run.</param>
    /// <returns>Whether the run will wait, and when not, why.</returns>
    public RunPauseResult Pause(RunJob job)
    {
        lock (_lock)
        {
            if (job.Place != RunPlace.Running || job.Control is not { } control)
            {
                return RunPauseResult.NotRunning;
            }

            var took = false;
            if (!job.MayWait)
            {
                if (ControlledWait(job) is not null)
                {
                    return RunPauseResult.NoPlace;
                }

                job.MayWait = took = true;
            }

            if (control.Pause())
            {
                return RunPauseResult.Paused;
            }

            job.MayWait = !took && job.MayWait;
            return RunPauseResult.NotRunning;
        }
    }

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
        List<RunJob> stopped;
        lock (_lock)
        {
            stopped = [.. _live.Values.Where(job => job.WorkspaceId == workspaceId && job.ProjectId == projectId)];
        }

        // Outside the lock, as in StopAll.
        foreach (var job in stopped)
        {
            job.Stop();
        }

        lock (_lock)
        {
            Dispatch();
        }

        if (stopped.Count > 0)
        {
            await Task.WhenAny(Task.WhenAll(stopped.Select(job => job.Feed.Completion)), Task.Delay(wait)).ConfigureAwait(false);
        }
    }

    private static bool SameUser(RunJob one, RunJob other) =>
        one.WorkspaceId == other.WorkspaceId && string.Equals(one.Actor.UserId, other.Actor.UserId, StringComparison.Ordinal);

    // Hands every waiting run that has a place to the worker, in the order they came. A stopped run leaves the line at
    // once and takes no place: its worker only writes down that it never ran. Call it under the lock.
    private void Dispatch()
    {
        for (var index = 0; index < _waiting.Count;)
        {
            var job = _waiting[index];
            var stopped = job.Stopping.IsCancellationRequested;
            if (!stopped && WaitOf(job) is not null)
            {
                index++;
                continue;
            }

            _waiting.RemoveAt(index);
            job.Place = stopped ? RunPlace.Ending : RunPlace.Running;
            _ready.Writer.TryWrite(job);
        }
    }

    // What keeps a run from starting now: the narrowest cap first, so the person hears about their own runs before
    // the server's. Null when it has a place.
    private string? WaitOf(RunJob job)
    {
        var (user, workspace, server) = (0, 0, 0);
        foreach (var live in _live.Values)
        {
            if (live.Place != RunPlace.Running || ReferenceEquals(live, job))
            {
                continue;
            }

            server++;
            workspace += live.WorkspaceId == job.WorkspaceId ? 1 : 0;
            user += SameUser(live, job) ? 1 : 0;
        }

        return user >= Math.Max(1, limits.MaxRunningRunsPerUser) ? RunWaits.User
            : workspace >= Math.Max(1, limits.MaxRunningRunsPerWorkspace) ? RunWaits.Workspace
            : server >= Math.Max(1, limits.MaxRunningRuns) ? RunWaits.Server
            : job.MayWait ? ControlledWait(job)
            : null;
    }

    // The same for the runs that may wait for a person: a paused run holds memory, and maybe a model call, for as long
    // as the pause limit lets it.
    private string? ControlledWait(RunJob job)
    {
        var (user, workspace, server) = (0, 0, 0);
        foreach (var live in _live.Values)
        {
            if (live.Place != RunPlace.Running || !live.MayWait || ReferenceEquals(live, job))
            {
                continue;
            }

            server++;
            workspace += live.WorkspaceId == job.WorkspaceId ? 1 : 0;
            user += SameUser(live, job) ? 1 : 0;
        }

        return user >= Math.Max(1, limits.MaxControlledRunsPerUser) ? RunWaits.UserControlled
            : workspace >= Math.Max(1, limits.MaxControlledRunsPerWorkspace) ? RunWaits.WorkspaceControlled
            : server >= Math.Max(1, limits.MaxControlledRuns) ? RunWaits.ServerControlled
            : null;
    }
}

/// <summary>Where a run is in the <see cref="RunQueue"/>. Only the queue changes it.</summary>
internal enum RunPlace
{
    /// <summary>It holds a place while its request is saved.</summary>
    Held,

    /// <summary>It is saved and waits its turn.</summary>
    Waiting,

    /// <summary>Its worker has it: it runs, or waits for its starter at a pause or a question.</summary>
    Running,

    /// <summary>It was stopped before its turn, or it is over: it takes no place.</summary>
    Ending,
}

/// <summary>Why a run is refused before it is saved.</summary>
internal enum RunRefusal
{
    /// <summary>Its starter already has as many runs waiting or running as one person may.</summary>
    UserFull,

    /// <summary>The server already keeps as many runs that haven't started as it takes.</summary>
    ServerFull,
}

/// <summary>What became of a pause command.</summary>
internal enum RunPauseResult
{
    /// <summary>The run waits at the next place it can.</summary>
    Paused,

    /// <summary>The run hasn't started, already waits, or is over.</summary>
    NotRunning,

    /// <summary>No place is free among the runs that may wait for a person.</summary>
    NoPlace,
}

/// <summary>Where a live run is, for Executions.</summary>
/// <param name="Waits">What a run that hasn't started waits for, one of <see cref="RunWaits"/>; <see langword="null"/> once it runs.</param>
/// <param name="Paused">Whether it waits for its starter: at a pause, or with a question.</param>
/// <param name="UserId">Who started it.</param>
internal sealed record RunLive(string? Waits, bool Paused, string? UserId);
