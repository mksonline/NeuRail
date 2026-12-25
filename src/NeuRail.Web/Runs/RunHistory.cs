using System.Runtime.CompilerServices;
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
/// Keeps every run for Executions (R1.41, DEC-032): passes a run's events on as they come and stores them when the run
/// ends, however it ends (a refusal, a failure, a cancellation or a closed connection). The events are the ones the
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
/// The audit log (R4.10): <c>run.started</c> is written before the first event, so a run that dies leaves a trace, and
/// <c>run.finished</c> when the events end. Audit rows aren't run records: the run cap never prunes them.
/// </param>
internal sealed class RunHistory(NeuRailDbContext db, IWidgetCatalog catalog, NeuRailLimits limits, TimeProvider time, ILogger<RunHistory> logger, AuditLog audit)
{
    /// <summary>How many characters each preview keeps, in turn, while a run is too large to store.</summary>
    private static readonly int?[] PreviewSteps = [4000, 500, 0];

    /// <summary>Passes the run's events on and stores the run once they end.</summary>
    /// <param name="projectId">The project that runs.</param>
    /// <param name="workflow">The workflow that runs.</param>
    /// <param name="targetWidgetId">The widget "Run this step" aims at, if any.</param>
    /// <param name="events">The run's events.</param>
    /// <param name="actor">Who started the run, and what triggered it (R4.9).</param>
    /// <param name="abandon">
    /// Releases what the caller holds for the run (a paused run's place and control) when the run can't start: the
    /// events are then never read, so nothing downstream would release it.
    /// </param>
    /// <param name="cancellationToken">Stops passing events on; the run is still stored, as cancelled.</param>
    /// <returns>The same events.</returns>
    public async IAsyncEnumerable<RunEvent> RecordAsync(
        Guid projectId,
        WorkflowDocument workflow,
        string? targetWidgetId,
        IAsyncEnumerable<RunEvent> events,
        RunActor actor,
        Action? abandon = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var startedAt = time.GetUtcNow().UtcDateTime;
        var started = time.GetTimestamp();
        var seen = new List<RunEvent>();
        var run = new RunIdentity(Guid.NewGuid(), WorkflowHash.Of(workflow), actor);
        var subject = $"{projectId}/{workflow.Id}";

        // Before the first event (R4.10). A run whose start can't be recorded doesn't start.
        try
        {
            await audit.WriteAsync(
                new AuditEntry(AuditEventTypes.RunStarted, actor.UserId, db.CurrentWorkspaceId, subject)
                {
                    Details = new Dictionary<string, object?>
                    {
                        ["run"] = run.Id,
                        ["hash"] = run.Hash,
                        ["trigger"] = actor.Trigger,
                        ["administrator"] = actor.Administrator,
                        ["target"] = targetWidgetId is not null,
                    },
                },
                cancellationToken);
        }
        catch
        {
            abandon?.Invoke();
            throw;
        }

        try
        {
            await foreach (var runEvent in events.WithCancellation(cancellationToken))
            {
                seen.Add(ToStore(runEvent));
                yield return runEvent;
            }
        }
        finally
        {
            var record = await SaveAsync(run, projectId, workflow, targetWidgetId, startedAt, (long)time.GetElapsedTime(started).TotalMilliseconds, seen);
            await FinishedAsync(run, subject, record, seen);
        }
    }

    // What the engine counts today: how the run ended, its time, its steps and its tokens. The models and outside hosts
    // used and the highest label touched aren't counted by the engine yet; they come with the run service (AR-F17).
    private async Task FinishedAsync(RunIdentity run, string subject, RunRecord record, List<RunEvent> events)
    {
        var usages = events.Select(runEvent => runEvent switch
            {
                WidgetSucceeded succeeded => succeeded.Usage,
                WidgetFailed failed => failed.Usage,
                _ => null,
            })
            .OfType<ModelUsage>()
            .ToList();
        try
        {
            await audit.WriteAsync(
                new AuditEntry(AuditEventTypes.RunFinished, run.Actor.UserId, db.CurrentWorkspaceId, subject)
                {
                    Details = new Dictionary<string, object?>
                    {
                        ["run"] = run.Id,
                        ["hash"] = run.Hash,
                        ["status"] = record.Status.ToString(),
                        ["elapsedMs"] = record.ElapsedMilliseconds,
                        ["steps"] = events.Count(runEvent => runEvent is WidgetSucceeded or WidgetFailed),
                        ["failed"] = events.Count(runEvent => runEvent is WidgetFailed),
                        ["inputTokens"] = usages.Sum(usage => usage.InputTokens ?? 0),
                        ["outputTokens"] = usages.Sum(usage => usage.OutputTokens ?? 0),
                    },
                },
                CancellationToken.None);
        }
        catch (Exception exception) when (exception is DbUpdateException or System.Data.Common.DbException)
        {
            // The database is unavailable: the run itself still happened, and its start is on record.
            RunHistoryLog.NotStored(logger, exception, record.ProjectId);
        }
    }

    private async Task<RunRecord> SaveAsync(RunIdentity run, Guid projectId, WorkflowDocument workflow, string? targetWidgetId, DateTime startedAt, long elapsed, List<RunEvent> events)
    {
        var completed = events.OfType<RunCompleted>().LastOrDefault();
        var record = new RunRecord
        {
            Id = run.Id,
            StartedBy = run.Actor.UserId,
            StartedByAdministrator = run.Actor.Administrator,
            WorkflowHash = run.Hash,
            Trigger = run.Actor.Trigger,
            ProjectId = projectId,
            WorkflowId = workflow.Id,
            Status = RunStatuses.ToRecord(completed?.Status),
            TargetWidgetId = targetWidgetId,
            StartedAt = startedAt,
            ElapsedMilliseconds = completed?.ElapsedMilliseconds ?? elapsed,
            Message = Shorten(FirstError(events), RunRecord.MaxMessageLength),
            Labels = JsonSerializer.Serialize(Labels(workflow, events), JsonSerializerOptions.Web),
            Events = Serialize(events, limits.MaxRunBytes),
        };

        WorkflowVersion? version = null;
        try
        {
            // The run may have been cancelled with the request, but its record is still worth keeping. It names its
            // version (R8.6), which is saved with it in one write, so a draft never exists without the run that names it.
            for (var attempt = 0; ; attempt++)
            {
                version = await WorkflowVersions.ForRunAsync(db, projectId, workflow, startedAt, run.Actor.UserId, CancellationToken.None);
                record.WorkflowVersionId = version.Id;
                db.Runs.Add(record);
                try
                {
                    await db.SaveChangesAsync(CancellationToken.None);
                    break;
                }
                catch (DbUpdateException exception) when (attempt == 0 && DbErrors.IsUniqueViolation(exception))
                {
                    // Another run or a save made the same first version at the same moment: name that one.
                    db.Entry(record).State = EntityState.Detached;
                    db.Entry(version).State = EntityState.Detached;
                }
            }

            var excess = await db.Runs.CountAsync(CancellationToken.None) - limits.MaxRunsPerWorkspace;
            if (excess > 0)
            {
                var oldest = await db.Runs.OrderBy(run => run.StartedAt).ThenBy(run => run.Id).Take(excess).Select(run => run.Id).ToListAsync(CancellationToken.None);
                await db.Runs.Where(run => oldest.Contains(run.Id)).ExecuteDeleteAsync(CancellationToken.None);
                await WorkflowVersions.PruneDraftsAsync(db, CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or System.Data.Common.DbException)
        {
            // The project was deleted while it ran, or the database is unavailable or busy: the run itself still
            // happened, and its end is still audited.
            db.Entry(record).State = EntityState.Detached;
            if (version is not null && db.Entry(version).State == EntityState.Added)
            {
                db.Entry(version).State = EntityState.Detached;
            }

            RunHistoryLog.NotStored(logger, exception, projectId);
        }

        return record;
    }

    /// <summary>What names one run in its record and its audit events.</summary>
    /// <param name="Id">The run record's id.</param>
    /// <param name="Hash">The hash of the workflow that runs.</param>
    /// <param name="Actor">Who started it.</param>
    private sealed record RunIdentity(Guid Id, string Hash, RunActor Actor);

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
    private static RunEvent ToStore(RunEvent runEvent) => runEvent is ApprovalRequested asked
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
}
