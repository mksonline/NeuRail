using System.Text;
using System.Text.Json;
using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Appends a running run's events to its log in the database (R8.12), so a run the server stops with still shows what
/// happened before. Events are written in chunks: about once a second, and at once when the run starts to wait for a
/// person (a pause or a question), since that wait can be long. It writes through a database context of its own, fixed
/// to the run's workspace, because the run's widgets use the scope's context while this writes. The log on disk holds
/// at most <see cref="NeuRailLimits.MaxRunBytes"/> of events; past that only the count goes on. A log that can't be
/// written never stops the run: the run's record is still written from memory when it ends.
/// </summary>
internal sealed class RunLogWriter : IAsyncDisposable
{
    /// <summary>How long events wait in memory before they are written.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly RunJob _job;
    private readonly DbContextOptions<NeuRailDbContext> _options;
    private readonly ILogger _logger;
    private readonly int _maxBytes;
    private readonly List<RunEvent> _pending = [];
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _loop;
    private int _written;
    private long _bytes;
    private bool _full;
    private bool _failed;

    /// <summary>Starts the log of a run.</summary>
    /// <param name="job">The run.</param>
    /// <param name="options">The database's options, for the writer's own context.</param>
    /// <param name="limits">The configured limits.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">Logs a chunk that couldn't be written, by run id.</param>
    public RunLogWriter(RunJob job, DbContextOptions<NeuRailDbContext> options, NeuRailLimits limits, TimeProvider time, ILogger logger)
    {
        _job = job;
        _options = options;
        _logger = logger;
        _maxBytes = limits.MaxRunBytes;
        _loop = Task.Run(() => LoopAsync(time));
    }

    /// <summary>Adds the run's next event, in the form it is stored.</summary>
    /// <param name="stored">The event.</param>
    public void Add(RunEvent stored)
    {
        lock (_pending)
        {
            _pending.Add(stored);
        }
    }

    /// <summary>Writes the events that wait, as one chunk.</summary>
    /// <returns>A task that completes when they are written, or couldn't be.</returns>
    public async Task FlushAsync()
    {
        await _writing.WaitAsync().ConfigureAwait(false);
        try
        {
            List<RunEvent> batch;
            lock (_pending)
            {
                if (_pending.Count == 0)
                {
                    return;
                }

                batch = [.. _pending];
                _pending.Clear();
            }

            var first = _written + 1;
            _written += batch.Count;
            if (_failed)
            {
                return;
            }

            var json = _full ? "[]" : JsonSerializer.Serialize<IReadOnlyList<RunEvent>>(batch, JsonSerializerOptions.Web);
            _bytes += Encoding.UTF8.GetByteCount(json);
            if (!_full && _bytes > _maxBytes)
            {
                // The log is as large as a stored run may be: from here only the count goes on.
                (_full, json) = (true, "[]");
            }

            await using var db = new NeuRailDbContext(_options, new FixedWorkspaceContext(_job.WorkspaceId));
            db.RunLogChunks.Add(new RunLogChunk { Id = Guid.NewGuid(), RunId = _job.Id, First = first, Count = batch.Count, Events = json });
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            await db.Runs.Where(run => run.Id == _job.Id)
                .ExecuteUpdateAsync(run => run.SetProperty(row => row.EventCount, _written), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // The run's project was deleted, or the database is busy or gone: the run goes on without the rest of its
            // log on disk, and its record is still written from memory at the end. Said once, not every second.
            _failed = true;
            RunLogLog.NotWritten(_logger, exception, _job.Id);
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _closing.Dispose();
        _writing.Dispose();
    }

    private async Task LoopAsync(TimeProvider time)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Interval, time, _closing.Token).ConfigureAwait(false);
                await FlushAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}

/// <summary>Log messages of the run log: ids only.</summary>
internal static partial class RunLogLog
{
    [LoggerMessage(EventId = 3006, Level = LogLevel.Warning, Message = "The log of run {RunId} couldn't be written; it goes on without it")]
    public static partial void NotWritten(ILogger logger, Exception exception, Guid runId);

    [LoggerMessage(EventId = 3007, Level = LogLevel.Warning, Message = "{Count} runs were cut short by the server stopping and are marked as interrupted")]
    public static partial void Recovered(ILogger logger, int count);

    [LoggerMessage(EventId = 3008, Level = LogLevel.Warning, Message = "Run {RunId} was cut short by the server stopping and couldn't be marked as interrupted")]
    public static partial void NotMarked(ILogger logger, Exception exception, Guid runId);

    [LoggerMessage(EventId = 3009, Level = LogLevel.Warning, Message = "Another server holds this data directory's lock, so no run was marked as interrupted here")]
    public static partial void NotRecovered(ILogger logger, Exception exception);
}
