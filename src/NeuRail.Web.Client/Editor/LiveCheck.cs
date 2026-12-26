using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The live check (R4.12, AR-F13): a short moment after an edit the editor asks the server to check the workflow as it
/// is on the canvas, so cards and fields show the server's issues, the widgets' own rules included, without pressing
/// Check. Edits that follow each other restart the wait; an answer for an older edit is dropped; nothing is sent while
/// a run is active (the check follows when it ends) or when cards were only moved or collapsed; and at most one check goes out per
/// <see cref="LiveCheckSettings.MinInterval"/>, so typing stays far below Check's rate limit. A check that fails is skipped quietly: the
/// browser's own checks still show.
/// </summary>
public sealed class LiveCheck : IDisposable
{
    private readonly EditorSession _session;
    private readonly Func<WorkflowDocument, CancellationToken, Task<CheckResultDto>> _check;
    private readonly LiveCheckSettings _settings;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _pending;
    private long _notBefore;
    private string? _checked;
    private bool _waitingForRun;
    private bool _disposed;

    /// <summary>Creates the live check of a session and starts listening to its edits and its run.</summary>
    /// <param name="session">The editor's session.</param>
    /// <param name="check">Asks the server to check a workflow.</param>
    /// <param name="settings">The waits; <see cref="LiveCheckSettings.Default"/> by default.</param>
    /// <param name="time">The clock; the system's by default.</param>
    /// <param name="delay">Waits; <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> by default.</param>
    public LiveCheck(
        EditorSession session,
        Func<WorkflowDocument, CancellationToken, Task<CheckResultDto>> check,
        LiveCheckSettings? settings = null,
        TimeProvider? time = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(check);
        _session = session;
        _check = check;
        _settings = settings ?? LiveCheckSettings.Default;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? ((span, token) => Task.Delay(span, _time, token));
        _notBefore = _time.GetTimestamp();
        session.Model.Changed += Schedule;
        session.Run.Changed += OnRunChanged;
    }

    /// <summary>Raised after a check's answer was taken, so the page renders it.</summary>
    public event Action? Checked;

    /// <summary>Gets how many checks were sent.</summary>
    public int Sent { get; private set; }

    /// <summary>Gets the check that is waiting or on its way, if any; for tests.</summary>
    public Task Current { get; private set; } = Task.CompletedTask;

    /// <summary>Checks a moment from now: called for every edit, and once when the workflow opens.</summary>
    public void Schedule()
    {
        if (_disposed || !_settings.Enabled)
        {
            return;
        }

        _pending?.Cancel();
        _pending?.Dispose();
        _pending = new CancellationTokenSource();
        Current = RunAsync(_pending.Token);
    }

    /// <summary>
    /// Checks the workflow again although it didn't change: after the project's Configuration was saved, whose variables
    /// and allowed resources a check reads too.
    /// </summary>
    public void Again()
    {
        _checked = null;
        Schedule();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.Model.Changed -= Schedule;
        _session.Run.Changed -= OnRunChanged;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
    }

    private void OnRunChanged()
    {
        if (_waitingForRun && !_session.Run.IsRunning)
        {
            _waitingForRun = false;
            Schedule();
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var untilAllowed = _time.GetElapsedTime(_time.GetTimestamp(), _notBefore);
            await _delay(untilAllowed > _settings.Quiet ? untilAllowed : _settings.Quiet, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (_session.Run.IsRunning)
            {
                // A run is the server's own check and more; this one follows when the run ends.
                _waitingForRun = true;
                return;
            }

            var document = _session.Model.ToDocument();
            var fingerprint = Fingerprint(document);
            if (fingerprint == _checked)
            {
                return;
            }

            Sent++;
            _notBefore = _time.GetTimestamp() + (long)(_settings.MinInterval.TotalSeconds * _time.TimestampFrequency);
            var result = await _check(document, cancellationToken);

            // An edit since the request cancelled this token: its answer is about an older workflow, so it is dropped.
            cancellationToken.ThrowIfCancellationRequested();
            _checked = fingerprint;
            _session.SetCheck(result);
            Checked?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // A newer edit took over, or the page closed.
        }
        catch (ApiException exception)
        {
            if (exception.Status == 429)
            {
                _notBefore = _time.GetTimestamp() + (long)(_settings.BackOff.TotalSeconds * _time.TimestampFrequency);
            }

            // What the server said about an older workflow may no longer hold.
            _session.DropStaleCheck();
            Checked?.Invoke();
        }
    }

    // Moving or collapsing a card changes nothing a check reads, so neither counts as an edit.
    private static string Fingerprint(WorkflowDocument document) =>
        WorkflowSerializer.Write(document with { Widgets = [.. document.Widgets.Select(widget => widget with { Position = new Position(0, 0), Collapsed = false })] });
}

/// <summary>The waits of the <see cref="LiveCheck"/>.</summary>
/// <param name="Quiet">How long the editor waits after the last edit before it checks.</param>
/// <param name="MinInterval">The least time between two checks.</param>
/// <param name="BackOff">How long the editor waits after the server said it was asked too often (429).</param>
/// <param name="Enabled">Whether the editor checks as the user edits; the Check button works either way.</param>
public sealed record LiveCheckSettings(TimeSpan Quiet, TimeSpan MinInterval, TimeSpan BackOff, bool Enabled = true)
{
    /// <summary>
    /// The editor's waits: 350 ms of quiet, at most one check a second (60 a minute against a limit of 120), and half a
    /// minute after a 429. An issue reaches the card within a second of an edit (R4.12).
    /// </summary>
    public static LiveCheckSettings Default { get; } = new(TimeSpan.FromMilliseconds(350), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));
}
