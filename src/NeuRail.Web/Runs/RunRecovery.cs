using NeuRail.Core.Runs;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Runs;

/// <summary>
/// At start-up, before any run is taken: every run the database still shows as waiting or running was cut short when
/// the server last stopped, since the queue is in memory (R8.15, DEC-154). Each is marked as interrupted, its log
/// chunks are folded into its record with a last event that says so (FCH5901), and its end is audited. NeuRail runs
/// as one server per install (one process owns the queue). The server holds a lock file in its data directory while
/// it runs, so a second one started on the same data by mistake marks nothing.
/// </summary>
/// <param name="storage">Where the database and the data directory are: each workspace's runs are changed through a context fixed to it, and the server's lock is in the directory.</param>
/// <param name="limits">The configured limits.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs how many runs were marked.</param>
internal sealed class RunRecovery(IOptions<StorageOptions> storage, NeuRailLimits limits, TimeProvider time, ILogger<RunRecovery> logger)
    : IHostedService, IDisposable
{
    // Its own options, as the artifact store has: the registered ones are scoped, and this service lives as long as the server.
    private readonly DbContextOptions<NeuRailDbContext> _options = new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite(storage.Value.ConnectionString).Options;

    /// <summary>The file in the data directory a running server holds open, so a second one on the same data knows.</summary>
    internal const string LockFileName = "server.lock";

    private FileStream? _lock;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // A second server started on the same data by mistake must not mark the first one's live runs (security
        // review M30): the first holds this file open for as long as it runs.
        try
        {
            Directory.CreateDirectory(storage.Value.DataDirectory);
            _lock = new FileStream(Path.Combine(storage.Value.DataDirectory, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RunLogLog.NotRecovered(logger, exception);
            return;
        }

        await RecoverAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public void Dispose() => _lock?.Dispose();

    /// <summary>Marks the runs that were cut short.</summary>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How many runs were marked.</returns>
    internal async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        List<(Guid Id, Guid WorkspaceId)> cut;
        await using (var all = new NeuRailDbContext(_options, FixedWorkspaceContext.None))
        {
            var rows = await all.Runs.IgnoreQueryFilters().AsNoTracking()
                .Where(run => RunHistory.Live.Contains(run.Status))
                .Select(run => new { run.Id, run.WorkspaceId })
                .ToListAsync(cancellationToken);
            cut = [.. rows.Select(row => (row.Id, row.WorkspaceId))];
        }

        var marked = 0;
        foreach (var workspace in cut.GroupBy(run => run.WorkspaceId))
        {
            await using var db = new NeuRailDbContext(_options, new FixedWorkspaceContext(workspace.Key));
            var audit = new AuditLog(db, time);
            foreach (var (id, _) in workspace)
            {
                try
                {
                    await InterruptAsync(db, audit, id, cancellationToken);
                    marked++;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One run that can't be marked never stops the server from starting (security review M30).
                    db.ChangeTracker.Clear();
                    RunLogLog.NotMarked(logger, exception, id);
                }
            }
        }

        if (marked > 0)
        {
            RunLogLog.Recovered(logger, marked);
        }

        return marked;
    }

    private async Task InterruptAsync(NeuRailDbContext db, AuditLog audit, Guid id, CancellationToken cancellationToken)
    {
        if (await db.Runs.FirstOrDefaultAsync(run => run.Id == id, cancellationToken) is not { } record)
        {
            return;
        }

        var chunks = await db.RunLogChunks.AsNoTracking().Where(chunk => chunk.RunId == id).OrderBy(chunk => chunk.First).Select(chunk => chunk.Events).ToListAsync(cancellationToken);
        List<RunEvent> events = [.. chunks.SelectMany(RunHistory.ReadEvents)];
        if (events.Count == 0 || events[0] is not RunStarted)
        {
            events.Insert(0, new RunStarted(id.ToString("N"), record.WorkflowId));
        }

        if (events[^1] is not RunCompleted)
        {
            var elapsed = Math.Max(0, (long)(time.GetUtcNow().UtcDateTime - record.StartedAt).TotalMilliseconds);
            events.Add(new RunCompleted(RunStatus.Cancelled, [RunIssues.Interrupted()], elapsed));
            record.ElapsedMilliseconds = elapsed;
        }

        record.Status = RunRecordStatus.Interrupted;
        record.Message = RunIssues.Interrupted().Message;
        record.Events = RunHistory.Serialize(events, limits.MaxRunBytes);
        record.EventCount = events.Count;

        // The audit record saves the context, so the run's end and its audit are one write; the chunks go after.
        await audit.WriteAsync(
            RunHistory.Finished(record.StartedBy, record.WorkspaceId, record.ProjectId, record.WorkflowId, record.Id, record.WorkflowHash, record.Status, record.ElapsedMilliseconds, events),
            cancellationToken);
        await db.RunLogChunks.Where(chunk => chunk.RunId == id).ExecuteDeleteAsync(cancellationToken);
    }
}
