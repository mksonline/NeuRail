using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Keeps every run for Executions (R1.41, DEC-032): passes a run's events on as they come and stores them when the run
/// ends, however it ends (a refusal, a failure, a cancellation or a closed connection). The events are the ones the
/// browser receives, which the engine has already redacted. A run larger than <see cref="NeuRailLimits.MaxRunBytes"/>
/// is stored with shorter previews and trace details, and above <see cref="NeuRailLimits.MaxRunsPerWorkspace"/> the oldest runs go.
/// </summary>
/// <param name="db">The workspace-scoped database.</param>
/// <param name="catalog">The widget catalog, for the widgets' names.</param>
/// <param name="limits">The configured limits.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs a run that couldn't be stored.</param>
internal sealed class RunHistory(NeuRailDbContext db, IWidgetCatalog catalog, NeuRailLimits limits, TimeProvider time, ILogger<RunHistory> logger)
{
    /// <summary>How many characters each preview keeps, in turn, while a run is too large to store.</summary>
    private static readonly int?[] PreviewSteps = [4000, 500, 0];

    /// <summary>Passes the run's events on and stores the run once they end.</summary>
    /// <param name="projectId">The project that runs.</param>
    /// <param name="workflow">The workflow that runs.</param>
    /// <param name="targetWidgetId">The widget "Run this step" aims at, if any.</param>
    /// <param name="events">The run's events.</param>
    /// <param name="cancellationToken">Stops passing events on; the run is still stored, as cancelled.</param>
    /// <returns>The same events.</returns>
    public async IAsyncEnumerable<RunEvent> RecordAsync(
        Guid projectId,
        WorkflowDocument workflow,
        string? targetWidgetId,
        IAsyncEnumerable<RunEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var startedAt = time.GetUtcNow().UtcDateTime;
        var started = time.GetTimestamp();
        var seen = new List<RunEvent>();
        try
        {
            await foreach (var runEvent in events.WithCancellation(cancellationToken))
            {
                seen.Add(runEvent);
                yield return runEvent;
            }
        }
        finally
        {
            await SaveAsync(projectId, workflow, targetWidgetId, startedAt, (long)time.GetElapsedTime(started).TotalMilliseconds, seen);
        }
    }

    private async Task SaveAsync(Guid projectId, WorkflowDocument workflow, string? targetWidgetId, DateTime startedAt, long elapsed, List<RunEvent> events)
    {
        var completed = events.OfType<RunCompleted>().LastOrDefault();
        var record = new RunRecord
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            WorkflowId = workflow.Id,
            Status = completed?.Status switch
            {
                RunStatus.Succeeded => RunRecordStatus.Succeeded,
                RunStatus.Failed => RunRecordStatus.Failed,
                _ => RunRecordStatus.Cancelled,
            },
            TargetWidgetId = targetWidgetId,
            StartedAt = startedAt,
            ElapsedMilliseconds = completed?.ElapsedMilliseconds ?? elapsed,
            Message = Shorten(FirstError(events), RunRecord.MaxMessageLength),
            Labels = JsonSerializer.Serialize(Labels(workflow, events), JsonSerializerOptions.Web),
            Events = Serialize(events, limits.MaxRunBytes),
        };

        try
        {
            // The run may have been cancelled with the request, but its record is still worth keeping.
            db.Runs.Add(record);
            await db.SaveChangesAsync(CancellationToken.None);
            var excess = await db.Runs.CountAsync(CancellationToken.None) - limits.MaxRunsPerWorkspace;
            if (excess > 0)
            {
                var oldest = await db.Runs.OrderBy(run => run.StartedAt).ThenBy(run => run.Id).Take(excess).Select(run => run.Id).ToListAsync(CancellationToken.None);
                await db.Runs.Where(run => oldest.Contains(run.Id)).ExecuteDeleteAsync(CancellationToken.None);
            }
        }
        catch (DbUpdateException exception)
        {
            // The project was deleted while it ran, or the database is unavailable: the run itself still happened.
            db.Entry(record).State = EntityState.Detached;
            RunHistoryLog.NotStored(logger, exception, projectId);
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
