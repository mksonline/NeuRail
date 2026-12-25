using System.Runtime.CompilerServices;
using NeuRail.Core.Runs;

namespace NeuRail.Web.Runs;

/// <summary>
/// One live run's events in the order they happened (R8.10, R8.12): the worker appends, and any number of readers
/// follow from a position, each getting what it missed and then what comes. A reader that leaves changes nothing for
/// the run or for other readers. Positions count from 1; position 0 is before the first event.
/// </summary>
internal sealed class RunFeed
{
    private readonly Lock _lock = new();
    private readonly List<RunEvent> _events = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _completed;
    private int _readers;

    /// <summary>
    /// The most readers one run's log has at a time besides the request that started it: a few tabs and a reconnect
    /// or two. Each open reader holds a request until the run ends (security review M30).
    /// </summary>
    public const int MaxReaders = 8;

    /// <summary>Takes a reader's place at the feed.</summary>
    /// <returns>The place, freed when it is disposed; <see langword="null"/> when the feed has all its readers.</returns>
    public IDisposable? Reserve()
    {
        lock (_lock)
        {
            if (_readers >= MaxReaders)
            {
                return null;
            }

            _readers++;
        }

        return new Place(this);
    }

    private sealed class Place(RunFeed feed) : IDisposable
    {
        private int _freed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _freed, 1) == 0)
            {
                lock (feed._lock)
                {
                    feed._readers--;
                }
            }
        }
    }

    /// <summary>Completes when the feed is complete: the run is over and stored.</summary>
    public Task Completion => _completion.Task;

    /// <summary>How many events the run has had.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _events.Count;
            }
        }
    }

    /// <summary>Adds the run's next event and wakes the readers.</summary>
    /// <param name="runEvent">The event.</param>
    public void Append(RunEvent runEvent)
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            if (_completed)
            {
                return;
            }

            _events.Add(runEvent);
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.TrySetResult();
    }

    /// <summary>Ends the feed: readers get what is left, then their stream ends. Call it once the run is stored.</summary>
    public void Complete()
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            _completed = true;
            changed = _changed;
        }

        changed.TrySetResult();
        _completion.TrySetResult();
    }

    /// <summary>The events from a position on, as far as they exist.</summary>
    /// <param name="after">The position of the last event the caller has.</param>
    /// <returns>The events after it, oldest first.</returns>
    public IReadOnlyList<RunEvent> Snapshot(int after = 0)
    {
        lock (_lock)
        {
            return after >= _events.Count ? [] : _events.GetRange(Math.Max(0, after), _events.Count - Math.Max(0, after));
        }
    }

    /// <summary>Follows the run: the events after a position, then each new one, until the feed ends.</summary>
    /// <param name="after">The position of the last event the reader has; 0 for all of them.</param>
    /// <param name="cancellationToken">Ends this reader only.</param>
    /// <returns>Each event with its position.</returns>
    public async IAsyncEnumerable<RunLogEntry> ReadAsync(int after, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var next = Math.Max(0, after);
        while (true)
        {
            List<RunEvent> batch;
            Task changed;
            bool completed;
            lock (_lock)
            {
                batch = next >= _events.Count ? [] : _events.GetRange(next, _events.Count - next);
                changed = _changed.Task;
                completed = _completed;
            }

            foreach (var runEvent in batch)
            {
                yield return new RunLogEntry(++next, runEvent);
            }

            if (batch.Count > 0)
            {
                continue;
            }

            if (completed)
            {
                yield break;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>One event of a run's log with its position, which a reader gives back to go on from there.</summary>
/// <param name="Position">The event's position in its run, from 1.</param>
/// <param name="Event">The event.</param>
internal sealed record RunLogEntry(int Position, RunEvent Event);
