using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;
using NeuRail.Engine;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Runs;

/// <summary>
/// The live runs that stop at breakpoints (DEC-081) or have a widget that may ask before it acts (R7.7), by workspace, user and run id, so the run control endpoints can
/// step them. A run is held only while its streaming request is open: it is added when <see cref="RunStarted"/> passes
/// and removed when the stream ends, however it ends. Only the user who started a run finds it (owner decision Q3), and
/// each user may have at most <see cref="NeuRailLimits.MaxControlledRunsPerUser"/> such runs at once.
/// </summary>
/// <param name="limits">The configured limits.</param>
internal sealed class RunRegistry(NeuRailLimits limits)
{
    private readonly ConcurrentDictionary<(Guid Workspace, string User, string RunId), RunControl> _runs = new();
    private readonly ConcurrentDictionary<(Guid Workspace, string User), int> _leases = new();
    private readonly ConcurrentDictionary<(Guid Workspace, string User, string RunId), RunSubject> _subjects = new();

    /// <summary>Holds a place for one more controlled run of the user, or refuses when they have the most allowed.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <returns>The lease to pass to <see cref="TrackAsync"/>, or <see langword="null"/> at the cap.</returns>
    public Lease? Reserve(Guid workspaceId, string userId)
    {
        var key = (workspaceId, userId);
        while (true)
        {
            var held = _leases.GetOrAdd(key, 0);
            if (held >= limits.MaxControlledRunsPerUser)
            {
                return null;
            }

            if (_leases.TryUpdate(key, held + 1, held))
            {
                return new Lease(this, workspaceId, userId);
            }
        }
    }

    /// <summary>The live run the caller started, or <see langword="null"/> for any other run, also one of another user.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run's id.</param>
    /// <returns>The run's control, or <see langword="null"/>.</returns>
    public RunControl? Find(Guid workspaceId, string userId, string runId) =>
        _runs.TryGetValue((workspaceId, userId, runId), out var control) ? control : null;

    /// <summary>What a tracked run was started with, so an edit at a pause gets the checks the run got before it started.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run.</param>
    /// <returns>The workflow, project and Configuration; null when the run isn't tracked with them.</returns>
    public RunSubject? FindSubject(Guid workspaceId, string userId, string runId) =>
        _subjects.TryGetValue((workspaceId, userId, runId), out var subject) ? subject : null;

    /// <summary>Keeps a tracked run's workflow as edited at a pause, so the next edit builds on it and is checked with it.</summary>
    /// <param name="workspaceId">The caller's workspace.</param>
    /// <param name="userId">The caller.</param>
    /// <param name="runId">The run.</param>
    /// <param name="subject">The run's subject with the edited workflow.</param>
    public void UpdateSubject(Guid workspaceId, string userId, string runId, RunSubject subject)
    {
        var key = (workspaceId, userId, runId);
        if (_subjects.ContainsKey(key))
        {
            _subjects[key] = subject;
        }
    }

    /// <summary>Passes a run's events on, holding its control under its id from <see cref="RunStarted"/> until the stream ends.</summary>
    /// <param name="lease">The place reserved for the run; released, with the control, when the stream ends.</param>
    /// <param name="control">The run's control.</param>
    /// <param name="events">The run's events.</param>
    /// <param name="cancellationToken">Stops passing events on.</param>
    /// <param name="subject">What the run was started with, kept for edits at a pause.</param>
    /// <returns>The same events.</returns>
    public async IAsyncEnumerable<RunEvent> TrackAsync(
        Lease lease, RunControl control, IAsyncEnumerable<RunEvent> events, [EnumeratorCancellation] CancellationToken cancellationToken = default, RunSubject? subject = null)
    {
        try
        {
            await foreach (var runEvent in events.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (runEvent is RunStarted started)
                {
                    lease.Attach(started.RunId, control, subject);
                }

                yield return runEvent;
            }
        }
        finally
        {
            lease.Dispose();
            control.Dispose();
        }
    }

    /// <summary>How many controlled runs the registry holds; for tests.</summary>
    internal int Count => _runs.Count;

    private void Release(Guid workspaceId, string userId, string? runId)
    {
        if (runId is not null)
        {
            _runs.TryRemove((workspaceId, userId, runId), out _);
            _subjects.TryRemove((workspaceId, userId, runId), out _);
        }

        _leases.AddOrUpdate((workspaceId, userId), 0, (_, held) => Math.Max(0, held - 1));
        _leases.TryRemove(KeyValuePair.Create((workspaceId, userId), 0));
    }

    /// <summary>One user's place for one controlled run; disposing it releases the place and forgets the run.</summary>
    internal sealed class Lease : IDisposable
    {
        private readonly RunRegistry _registry;
        private readonly Guid _workspaceId;
        private readonly string _userId;
        private string? _runId;
        private int _disposed;

        internal Lease(RunRegistry registry, Guid workspaceId, string userId)
        {
            _registry = registry;
            _workspaceId = workspaceId;
            _userId = userId;
        }

        /// <summary>Holds the run's control under its id.</summary>
        /// <param name="runId">The run's id.</param>
        /// <param name="control">The run's control.</param>
        /// <param name="subject">What the run was started with; null when it takes no edits.</param>
        public void Attach(string runId, RunControl control, RunSubject? subject = null)
        {
            _runId = runId;
            if (subject is not null)
            {
                _registry._subjects[(_workspaceId, _userId, runId)] = subject;
            }

            _registry._runs[(_workspaceId, _userId, runId)] = control;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _registry.Release(_workspaceId, _userId, _runId);
            }
        }
    }
}

/// <summary>What a run that stops at breakpoints was started with (security review, Iteration 3 close).</summary>
/// <param name="Workflow">The workflow as it was checked before the run.</param>
/// <param name="ProjectId">The project that runs it.</param>
/// <param name="Configuration">The project's Configuration.</param>
internal sealed record RunSubject(NeuRail.Core.Model.WorkflowDocument Workflow, Guid ProjectId, NeuRail.Core.Model.ProjectConfiguration? Configuration);
