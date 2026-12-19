namespace NeuRail.Engine;

/// <summary>
/// One widget's time quota (DEC-044) that stops while the run waits at a breakpoint inside the widget (DEC-081): a
/// pause neither fails the widget nor uses up its time, and resuming gives back what was left.
/// </summary>
internal sealed class StepTimeout : IDisposable
{
    private readonly CancellationTokenSource _source;
    private readonly TimeProvider _time;
    private readonly TimeSpan _budget;
    private TimeSpan _used;
    private long _since;

    /// <summary>Starts the quota.</summary>
    /// <param name="budget">The time the widget may take.</param>
    /// <param name="timeProvider">The clock.</param>
    public StepTimeout(TimeSpan budget, TimeProvider timeProvider)
    {
        _budget = budget;
        _time = timeProvider;
        _source = new CancellationTokenSource(budget, timeProvider);
        _since = timeProvider.GetTimestamp();
    }

    /// <summary>Cancelled when the widget has used its time.</summary>
    public CancellationToken Token => _source.Token;

    /// <summary>Whether the widget has used its time.</summary>
    public bool IsCancellationRequested => _source.IsCancellationRequested;

    /// <summary>How long the widget waited at breakpoints, which its timing leaves out.</summary>
    public TimeSpan Paused { get; private set; }

    /// <summary>Stops the clock.</summary>
    public void Pause()
    {
        _used += _time.GetElapsedTime(_since);
        _since = _time.GetTimestamp();
        _source.CancelAfter(Timeout.InfiniteTimeSpan);
    }

    /// <summary>Starts the clock again with the time that was left.</summary>
    public void Resume()
    {
        Paused += _time.GetElapsedTime(_since);
        _since = _time.GetTimestamp();
        var left = _budget - _used;
        if (left <= TimeSpan.Zero)
        {
            _source.Cancel();
        }
        else
        {
            _source.CancelAfter(left);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _source.Dispose();
}
