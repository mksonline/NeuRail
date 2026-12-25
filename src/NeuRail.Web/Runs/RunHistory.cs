using System.Text;
using System.Text.Json;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Keeps every run for Executions (R1.41, DEC-032): saves a run's request before it runs (R8.8) and stores its events
/// when it ends, however it ends (a refusal, a failure, a stop or the server stopping). The events are the ones the
/// browser receives, which the engine has already redacted, but for a question's inputs: the person who answers sees
/// them whole, so only their names are kept. A run larger than <see cref="NeuRailLimits.MaxRunBytes"/>
/// is stored with shorter previews and trace details, and above <see cref="NeuRailLimits.MaxRunsPerWorkspace"/> the oldest runs go.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="catalog">The widget catalog, for the widgets' names.</param>
/// <param name="limits">The configured limits.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs a run that couldn't be stored.</param>
/// <param name="audit">
/// The audit log (R4.10): <c>run.started</c> is written with the request, before anything runs, so a run that dies
/// leaves a trace, and <c>run.finished</c> when the events end. Audit rows aren't run records: the run cap never prunes them.
/// </param>
internal sealed class RunHistory(NeuRailDbContext db, IWidgetCatalog catalog, NeuRailLimits limits, TimeProvider time, ILogger<RunHistory> logger, AuditLog audit)
{
    /// <summary>How many characters each preview keeps, in turn, while a run is too large to store.</summary>
    private static readonly int?[] PreviewSteps = [4000, 500, 0];

    /// <summary>
    /// Saves a run's request before anything runs (R8.8): its record, waiting, with who asked, the version it names
    /// (R8.6) and its options and inputs, and the audit record of its start (R4.10), in one write. A run whose request
    /// or start can't be recorded doesn't start: this throws and nothing is kept.
    /// </summary>
    /// <param name="job">The accepted run.</param>
    /// <param name="cancellationToken">Cancels the write; the run then doesn't start.</param>
    /// <returns>A task that completes when the request is saved.</returns>
    public async Task AcceptAsync(RunJob job, CancellationToken cancellationToken)
    {
        var hash = WorkflowHash.Of(job.Workflow);
        var record = new RunRecord
        {
            Id = job.Id,
            StartedBy = job.Actor.UserId,
            StartedByAdministrator = job.Actor.Administrator,
            WorkflowHash = hash,
            Trigger = job.Actor.Trigger,
            ProjectId = job.ProjectId,
            WorkflowId = job.Workflow.Id,
            Status = RunRecordStatus.Queued,
            TargetWidgetId = job.Request.TargetWidgetId,
            StartedAt = job.StartedAt,
            Labels = "{}",
            Events = "[]",
            Request = JsonSerializer.Serialize(job.Request, JsonSerializerOptions.Web),
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        for (var attempt = 0; ; attempt++)
        {
            // The version is saved with the run that names it, so a draft never exists without one.
            var version = await WorkflowVersions.ForRunAsync(db, job.ProjectId, job.Workflow, job.StartedAt, job.Actor.UserId, cancellationToken);
            record.WorkflowVersionId = version.Id;
            db.Runs.Add(record);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateException exception) when (attempt == 0 && DbErrors.IsUniqueViolation(exception))
            {
                // Another run or a save made the same first version at the same moment: name that one.
                db.Entry(record).State = EntityState.Detached;
                db.Entry(version).State = EntityState.Detached;
            }
        }

        await audit.WriteAsync(
            new AuditEntry(AuditEventTypes.RunStarted, job.Actor.UserId, db.CurrentWorkspaceId, Subject(job))
            {
                Details = new Dictionary<string, object?>
                {
                    ["run"] = job.Id,
                    ["hash"] = hash,
                    ["trigger"] = job.Actor.Trigger,
                    ["administrator"] = job.Actor.Administrator,
                    ["target"] = job.Request.TargetWidgetId is not null,
                },
            },
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await PruneAsync();
    }

    /// <summary>Marks a waiting run as running, when its worker takes it.</summary>
    /// <param name="job">The run.</param>
    /// <returns>Whether the run's record is still there; a run whose project was deleted while it waited doesn't start.</returns>
    public async Task<bool> StartAsync(RunJob job)
    {
        try
        {
            return await db.Runs
                .Where(run => run.Id == job.Id && run.Status == RunRecordStatus.Queued)
                .ExecuteUpdateAsync(run => run.SetProperty(row => row.Status, RunRecordStatus.Running), CancellationToken.None) > 0;
        }
        catch (Exception exception) when (exception is DbUpdateException or System.Data.Common.DbException)
        {
            RunHistoryLog.NotStored(logger, exception, job.ProjectId);
            return false;
        }
    }

    /// <summary>
    /// Stores how a run ended, however it ended (a refusal, a failure, a stop or the server stopping): its status, its
    /// events and its labels, and the audit record of its end. The Chat message was never in the saved request.
    /// </summary>
    /// <param name="job">The run.</param>
    /// <param name="events">The run's events, in the form they are stored (<see cref="ToStore"/>).</param>
    /// <returns>A task that completes when the run is stored, or couldn't be.</returns>
    public async Task FinishAsync(RunJob job, List<RunEvent> events)
    {
        var completed = events.OfType<RunCompleted>().LastOrDefault();
        var status = job.Interrupted ? RunRecordStatus.Interrupted : RunStatuses.ToRecord(completed?.Status);
        var elapsed = completed?.ElapsedMilliseconds ?? (long)time.GetElapsedTime(job.StartedTimestamp).TotalMilliseconds;
        // One statement, not the run's tracked rows: whatever a widget left unsaved in this scope's context can't
        // stop the run's end from being written (security review M29). The project may have been deleted while it
        // ran: then there is no record to finish, and nothing changes. A write that fails is tried again after a
        // moment, and the last try keeps only how the run ended: a busy database, or events that can't be written,
        // must not leave the run looking as if it still ran. Nothing may throw here: a worker has nobody to throw to.
        var written = false;
        for (var attempt = 0; attempt <= FinishWaits.Length; attempt++)
        {
            try
            {
                var last = attempt == FinishWaits.Length;
                var message = Shorten(FirstError(events), RunRecord.MaxMessageLength);
                var labels = last ? "{}" : JsonSerializer.Serialize(Labels(job.Workflow, events), JsonSerializerOptions.Web);

                // The last try doesn't touch the run's other events at all: one of them may be what can't be written.
                var json = last
                    ? Serialize([.. events.OfType<RunCompleted>().TakeLast(1).Select(ended => ended with { Issues = [] })], limits.MaxRunBytes)
                    : Serialize(events, limits.MaxRunBytes);
                await db.Runs.Where(run => run.Id == job.Id).ExecuteUpdateAsync(
                    run => run
                        .SetProperty(row => row.Status, status)
                        .SetProperty(row => row.ElapsedMilliseconds, elapsed)
                        .SetProperty(row => row.Message, message)
                        .SetProperty(row => row.Labels, labels)
                        .SetProperty(row => row.Events, json)
                        .SetProperty(row => row.EventCount, events.Count),
                    CancellationToken.None);

                written = true;
                break;
            }
            catch (Exception exception)
            {
                RunHistoryLog.NotStored(logger, exception, job.ProjectId);
                if (attempt < FinishWaits.Length)
                {
                    await Task.Delay(FinishWaits[attempt], time, CancellationToken.None);
                }
            }
        }

        try
        {
            // The record holds the run's events now: its log on disk has done its work (R8.12). Apart from the write
            // above, so a delete that fails never makes that write happen again in its shorter form (security review
            // M31); chunks left behind go with their run. A run whose end couldn't be written keeps its log: the next
            // start of the server folds it into the record (R8.15).
            if (written)
            {
                await db.RunLogChunks.Where(chunk => chunk.RunId == job.Id).ExecuteDeleteAsync(CancellationToken.None);
            }
        }
        catch (Exception exception)
        {
            RunHistoryLog.NotStored(logger, exception, job.ProjectId);
        }

        try
        {
            await audit.WriteAsync(
                Finished(job.Actor.UserId, db.CurrentWorkspaceId, job.ProjectId, job.Workflow.Id, job.Id, WorkflowHash.Of(job.Workflow), status, elapsed, events),
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            // The database is unavailable: the run itself still happened, and its start is on record.
            RunHistoryLog.NotStored(logger, exception, job.ProjectId);
        }
    }

    /// <summary>
    /// The audit record of a run's end (R4.10), the same wherever a run ends: here, or at start-up for a run a restart
    /// cut short. What the engine counts today: how the run ended, its time, its steps and its tokens. The models and
    /// outside hosts used and the highest label touched aren't counted by the engine yet (AR-F17).
    /// </summary>
    /// <param name="userId">Who started the run.</param>
    /// <param name="workspaceId">The run's workspace.</param>
    /// <param name="projectId">The run's project.</param>
    /// <param name="workflowId">The run's workflow.</param>
    /// <param name="runId">The run.</param>
    /// <param name="hash">The hash of the workflow it ran.</param>
    /// <param name="status">How it ended.</param>
    /// <param name="elapsed">How long it took, in milliseconds.</param>
    /// <param name="events">Its events.</param>
    /// <returns>The entry.</returns>
    internal static AuditEntry Finished(
        string? userId, Guid? workspaceId, Guid projectId, string workflowId, Guid runId, string? hash, RunRecordStatus status, long elapsed, IReadOnlyList<RunEvent> events)
    {
        var usages = events.Select(runEvent => runEvent switch
            {
                WidgetSucceeded succeeded => succeeded.Usage,
                WidgetFailed failed => failed.Usage,
                _ => null,
            })
            .OfType<ModelUsage>()
            .ToList();
        return new AuditEntry(AuditEventTypes.RunFinished, userId, workspaceId, $"{projectId}/{workflowId}")
        {
            Details = new Dictionary<string, object?>
            {
                ["run"] = runId,
                ["hash"] = hash,
                ["status"] = status.ToString(),
                ["elapsedMs"] = elapsed,
                ["steps"] = events.Count(runEvent => runEvent is WidgetSucceeded or WidgetFailed),
                ["failed"] = events.Count(runEvent => runEvent is WidgetFailed),
                ["inputTokens"] = usages.Sum(usage => usage.InputTokens ?? 0),
                ["outputTokens"] = usages.Sum(usage => usage.OutputTokens ?? 0),
            },
        };
    }

    /// <summary>A stored run's events, as <see cref="Serialize"/> wrote them.</summary>
    /// <param name="json">The stored JSON array.</param>
    /// <returns>The events; none when the JSON can't be read, which only a database changed outside NeuRail gives.</returns>
    internal static List<RunEvent> ReadEvents(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<RunEvent>>(json, JsonSerializerOptions.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>How long a run's end waits before each new try to write it down; after the last, only how it ended is written.</summary>
    internal static readonly TimeSpan[] FinishWaits = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <summary>The statuses of a run that isn't over: Executions' deletes and the run cap leave such runs alone.</summary>
    internal static readonly RunRecordStatus[] Live = [RunRecordStatus.Queued, RunRecordStatus.Running];

    private static string Subject(RunJob job) => $"{job.ProjectId}/{job.Workflow.Id}";

    // Above the cap the oldest runs go, with the drafts only they named. A run that waits or runs is never one of them.
    private async Task PruneAsync()
    {
        try
        {
            var excess = await db.Runs.CountAsync(CancellationToken.None) - limits.MaxRunsPerWorkspace;
            if (excess > 0)
            {
                var oldest = await db.Runs
                    .Where(run => !Live.Contains(run.Status))
                    .OrderBy(run => run.StartedAt)
                    .ThenBy(run => run.Id)
                    .Take(excess)
                    .Select(run => run.Id)
                    .ToListAsync(CancellationToken.None);
                await db.Runs.Where(run => oldest.Contains(run.Id)).ExecuteDeleteAsync(CancellationToken.None);
                await WorkflowVersions.PruneDraftsAsync(db, CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or System.Data.Common.DbException)
        {
            RunHistoryLog.NotPruned(logger, exception);
        }
    }

    // Each widget's label as the run saw it, so a run still reads well after its widgets are renamed or removed.
    // The labels of the widgets the events name, so a refused run of a huge workflow doesn't store every label.
    private Dictionary<string, string> Labels(WorkflowDocument workflow, List<RunEvent> events)
    {
        var named = events.Select(runEvent => runEvent switch
            {
                WidgetStarted started => started.WidgetId,
                WidgetSucceeded succeeded => succeeded.WidgetId,
                WidgetFailed failed => failed.WidgetId,
                WidgetSkipped skipped => skipped.WidgetId,
                IssueRaised raised => raised.WidgetId,
                ResultPublished published => published.WidgetId,
                RunPaused paused => paused.WidgetId,
                ApprovalRequested asked => asked.WidgetId,
                ToolCallReported reported => reported.WidgetId,
                _ => null,
            })
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        return workflow.Widgets
            .Where(node => named.Contains(node.Id))
            .GroupBy(node => node.Id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.First() is var node && !string.IsNullOrWhiteSpace(node.Label)
                    ? Shorten(node.Label, RunRecord.MaxMessageLength)!
                    : catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.Name : Shorten(node.Type, RunRecord.MaxMessageLength)!,
                StringComparer.Ordinal);
    }

    private static string? FirstError(List<RunEvent> events) =>
        events.OfType<RunCompleted>().SelectMany(completed => completed.Issues).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error)?.Message
        ?? events.OfType<WidgetFailed>().FirstOrDefault()?.Message;

    /// <summary>The events as JSON, with shorter previews and results while they are larger than <paramref name="maxBytes"/>.</summary>
    /// <param name="events">The events.</param>
    /// <param name="maxBytes">The most bytes to store.</param>
    /// <returns>The JSON array.</returns>
    internal static string Serialize(IReadOnlyList<RunEvent> events, int maxBytes)
    {
        var json = JsonSerializer.Serialize(events, JsonSerializerOptions.Web);
        foreach (var keep in PreviewSteps)
        {
            if (Encoding.UTF8.GetByteCount(json) <= maxBytes)
            {
                break;
            }

            json = JsonSerializer.Serialize<IReadOnlyList<RunEvent>>([.. events.Select(runEvent => Shorten(runEvent, keep!.Value))], JsonSerializerOptions.Web);
        }

        // Still too large without previews (thousands of steps or issues): keep only how the run ended; the record's
        // message still names the first error.
        return Encoding.UTF8.GetByteCount(json) <= maxBytes
            ? json
            : JsonSerializer.Serialize<IReadOnlyList<RunEvent>>(
                [.. events.OfType<RunCompleted>().TakeLast(1).Select(completed => completed with { Issues = [] })], JsonSerializerOptions.Web);
    }

    // What a question showed is whole and unmasked, for the one person who answers it (R7.7); the record is for everyone
    // in the workspace, and the call's own events hold the masked, shortened values.
    internal static RunEvent ToStore(RunEvent runEvent) => runEvent is ApprovalRequested asked
        ? asked with { Inputs = asked.Inputs.ToDictionary(input => input.Key, _ => string.Empty, StringComparer.Ordinal) }
        : runEvent;

    private static RunEvent Shorten(RunEvent runEvent, int keep) => runEvent switch
    {
        WidgetSucceeded succeeded => succeeded with
        {
            Outputs = [.. succeeded.Outputs.Select(output => output with { Text = Shorten(output.Text, keep) ?? string.Empty })],
            Inputs = [.. succeeded.Inputs.Select(input => input with { Text = Shorten(input.Text, keep) ?? string.Empty })],
        },
        ResultPublished published => published with
        {
            Value = Shorten(published.Value as string ?? JsonSerializer.Serialize(published.Value, JsonSerializerOptions.Web), keep),
        },
        ToolCallReported reported => reported with
        {
            Call = reported.Call with
            {
                Inputs = reported.Call.Inputs.ToDictionary(input => input.Key, input => Shorten(input.Value, keep)!, StringComparer.Ordinal),
                Result = Shorten(reported.Call.Result, keep),
            },
        },
        // Trace details (DEC-070) can each hold thousands of characters, such as a context pack: shortened alike, and
        // gone once previews are, so the run's trace lines survive (R3.4).
        TraceRaised trace when trace.Entry.Details is { Count: > 0 } details => trace with
        {
            Entry = trace.Entry with
            {
                Details = keep == 0 ? null : details.ToDictionary(pair => pair.Key, pair => Shorten(pair.Value, keep)!, StringComparer.Ordinal),
            },
        },
        _ => runEvent,
    };

    private static string? Shorten(string? text, int keep) => text is null || text.Length <= keep
        ? text
        : keep == 0 ? "…" : text[..keep] + "…";
}

/// <summary>Who started a run and what triggered it (R4.9, Q8): ids and flags only.</summary>
/// <param name="UserId">The user's id, if known.</param>
/// <param name="Administrator">Whether the user was an administrator when the run started.</param>
/// <param name="Trigger">One of the <see cref="RunTriggers"/>.</param>
internal sealed record RunActor(string? UserId, bool Administrator, string Trigger);

/// <summary>Log messages of <see cref="RunHistory"/>.</summary>
internal static partial class RunHistoryLog
{
    /// <summary>A run couldn't be stored.</summary>
    /// <param name="logger">The logger.</param>
    /// <param name="exception">Why.</param>
    /// <param name="projectId">The project that ran.</param>
    [LoggerMessage(EventId = 3001, Level = LogLevel.Warning, Message = "A run of project {ProjectId} couldn't be stored for Executions")]
    public static partial void NotStored(ILogger logger, Exception exception, Guid projectId);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Warning, Message = "The oldest runs above the run cap couldn't be removed")]
    public static partial void NotPruned(ILogger logger, Exception exception);
}
