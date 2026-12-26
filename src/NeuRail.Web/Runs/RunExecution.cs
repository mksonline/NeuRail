using System.Runtime.CompilerServices;
using NeuRail.Core.References;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Engine;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Api;
using NeuRail.Web.Artifacts;
using NeuRail.Web.Hosting;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Runs;

/// <summary>
/// Runs one accepted request in its worker's scope (R8.9): everything here, from the checks before the run to its
/// record, reads the workspace and the person of the saved request, because the scope's workspace is the request's
/// (<see cref="Hosting.RunWorkspace"/>) and no connection or signed-in caller exists in it. The run's events go to its
/// feed for whoever follows it; nobody following changes nothing, and only a stop ends it early (R8.10, R8.11).
/// </summary>
/// <param name="db">The database, scoped to the run's workspace.</param>
/// <param name="runner">The engine.</param>
/// <param name="checks">The checks a run gets before it starts, made again here: time may have passed since the request.</param>
/// <param name="history">Stores the run.</param>
/// <param name="chat">The scope's Chat message, for a Chat run.</param>
/// <param name="memory">Remembers an answered Chat turn where Memory is on.</param>
/// <param name="sweeper">Cleans up the workspace's artifacts when due.</param>
/// <param name="engineOptions">The engine's limits.</param>
/// <param name="database">The database's options, for the run log's own context.</param>
/// <param name="limits">The configured limits.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">Logs a run that stopped on an unexpected error, by id.</param>
internal sealed class RunExecution(
    NeuRailDbContext db,
    WorkflowRunner runner,
    RunChecks checks,
    RunHistory history,
    RunChatSession chat,
    ChatMemory memory,
    ArtifactSweeper sweeper,
    EngineOptions engineOptions,
    DbContextOptions<NeuRailDbContext> database,
    NeuRailLimits limits,
    TimeProvider time,
    ILogger<RunExecution> logger)
{
    /// <summary>Runs the request to its end and stores it. Never throws: a failure ends the run and is logged.</summary>
    /// <param name="job">The accepted run.</param>
    /// <returns>A task that completes when the run is stored.</returns>
    public async Task RunAsync(RunJob job)
    {
        var stored = new List<RunEvent>();
        RunLogWriter? log = null;
        try
        {
            // Stopped while it waited, or its project is gone: it never starts.
            if (job.Stopping.IsCancellationRequested || !await history.StartAsync(job))
            {
                Add(new RunStarted(job.RunId, job.Workflow.Id));
                Add(new RunCompleted(RunStatus.Cancelled, job.Interrupted ? [RunIssues.Interrupted()] : [], 0));
                return;
            }

            log = new RunLogWriter(job, database, limits, time, logger);
            await foreach (var runEvent in EventsAsync(job).WithCancellation(job.Stopping))
            {
                // A run the server stops says so where it ends (R8.15), in its log as in its record.
                var next = runEvent is RunCompleted completed && job.Interrupted ? completed with { Issues = [.. completed.Issues, RunIssues.Interrupted()] } : runEvent;
                Keep(next);
                if (next is RunPaused or ApprovalRequested)
                {
                    // The run now waits for a person, maybe for long: what happened so far is on disk before anyone
                    // hears that it waits.
                    await log.FlushAsync();
                }

                job.Feed.Append(next);
            }
        }
        catch (OperationCanceledException) when (job.Stopping.IsCancellationRequested)
        {
            Complete(RunStatus.Cancelled, job.Interrupted ? [RunIssues.Interrupted()] : []);
        }
        catch (Exception exception)
        {
            // A worker has nobody to throw to: the run ends as failed, and the log has the reason.
            RunExecutionLog.Failed(logger, exception, job.Id, job.ProjectId);
            Complete(RunStatus.Failed, [RunIssues.ServerError()]);
        }
        finally
        {
            if (log is not null)
            {
                try
                {
                    await log.DisposeAsync();
                }
                catch (Exception exception)
                {
                    // The log on disk is a help, never a reason not to write the run's end (security review M31).
                    RunExecutionLog.Failed(logger, exception, job.Id, job.ProjectId);
                }
            }

            await history.FinishAsync(job, stored);
        }

        void Add(RunEvent runEvent)
        {
            Keep(runEvent);
            job.Feed.Append(runEvent);
        }

        void Keep(RunEvent runEvent)
        {
            var kept = RunHistory.ToStore(runEvent);
            stored.Add(kept);
            log?.Add(kept);
        }

        void Complete(RunStatus status, IReadOnlyList<ValidationIssue> issues)
        {
            if (stored.Count == 0)
            {
                Add(new RunStarted(job.RunId, job.Workflow.Id));
            }

            if (stored[^1] is not RunCompleted)
            {
                Add(new RunCompleted(status, issues, (long)time.GetElapsedTime(job.StartedTimestamp).TotalMilliseconds));
            }
        }
    }

    private async IAsyncEnumerable<RunEvent> EventsAsync(RunJob job, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (request, workflow, projectId) = (job.Request, job.Workflow, job.ProjectId);
        if (request.Chat is { } message)
        {
            chat.Start(message.Message, message.History, message.UseThis);
        }

        var issues = await checks.BeforeRunAsync(workflow, projectId, job.Configuration, cancellationToken);

        // Every run that starts has a control, so its starter can pause it from any tab (R8.16). Only a run that
        // holds a place among the runs that may wait for a person has its questions answered (DEC-081, R7.7, R8.17):
        // in any other, a widget that asks hears at once that nobody answers. A refused run has none.
        RunControl? control = null;
        if (issues.Count == 0)
        {
            // Clamped so a misconfigured limit can't throw here or at the first pause (security review M12d).
            var pauseLimit = TimeSpan.FromMinutes(Math.Clamp(engineOptions.PauseLimitMinutes, 1, 1440));
            control = new RunControl(time, pauseLimit)
            {
                StopsAtBreakpoints = request.StopAtBreakpoints && workflow.Widgets.Any(widget => widget.Breakpoints is { Count: > 0 }),
                AnswersQuestions = job.MayWait,
            };
        }

        IAsyncEnumerable<RunEvent> events;
        try
        {
            // Pinned sample data only for the editor's runs with Use pins on (DEC-091); published and API runs never ask.
            var pins = request.UsePins && issues.Count == 0 ? await PinEndpoints.ForRunAsync(db, projectId, workflow.Id, cancellationToken) : [];
            var projectName = await db.Projects.AsNoTracking().Where(row => row.Id == projectId).Select(row => row.Name).FirstAsync(cancellationToken);

            // Draft and plan preview only for the editor's runs (R3.20, DEC-089).
            var (mode, sample) = RunModes.For(RunSource.Editor, request.Mode, request.Sample);

            // A message to the Chat tab is answered by the Conversation and what it needs: what else the workflow makes
            // isn't made again for each message, and what is linked after the Conversation waits for Use this (R10.12).
            var chatTarget = request.Chat is { UseThis: null } ? ChatTarget(workflow) : null;
            var options = new RunOptions
            {
                RunId = job.RunId,
                Mode = mode,
                Sample = sample,
                UseCache = request.UseCache,
                Pins = pins,
                TargetWidgetId = request.TargetWidgetId ?? chatTarget,
                TargetMode = request.RunToHere || (request.TargetWidgetId is null && chatTarget is not null) ? RunTargetMode.RunToHere : RunTargetMode.RunThisStep,
                Scope = $"{projectId:N}/{workflow.Id}",
                WidgetTimeoutSeconds = job.Configuration?.WidgetTimeoutSeconds,
                Inputs = request.Inputs,
                ProjectVariables = (job.Configuration?.Variables ?? []).DistinctBy(variable => variable.Name, ReferenceNames.Comparer).ToDictionary(variable => variable.Name, variable => variable.Value, ReferenceNames.Comparer),
                Agents = job.Configuration?.Agents ?? [],
                Control = control,
                Project = new RunProject(projectId.ToString(), projectName, workflow.Id),
            };
            events = issues.Count > 0
                ? Refuse(job, issues)
                : runner.RunAsync(workflow, job.WorkspaceId.ToString(), options, cancellationToken);
        }
        catch
        {
            control?.Dispose();
            throw;
        }

        if (control is not null)
        {
            // Held by the run for the run control endpoints while its engine runs; they find it by its starter only.
            events = Controlled(job, control, events, cancellationToken);
        }

        if (request.Chat is { ConversationId: { } conversationId })
        {
            // Memory (R2.7): the answered turn is remembered only if the user has Memory on when it arrives.
            events = memory.RememberAsync(job.Actor.UserId, projectId, conversationId, chat.Message, events, cancellationToken);
        }

        // Once the run's events are out, its workspace's artifacts are cleaned up when due (DEC-092).
        await foreach (var runEvent in sweeper.AfterRunAsync(job.WorkspaceId, events, cancellationToken).WithCancellation(cancellationToken))
        {
            yield return runEvent;
        }
    }

    // The Conversation that takes its question from the Chat tab: the first whose Question isn't linked.
    private static string? ChatTarget(NeuRail.Core.Model.WorkflowDocument workflow) => workflow.Widgets
        .FirstOrDefault(node => node.Type == NeuRail.Widgets.Models.ConversationWidget.TypeId && !workflow.Links.Any(link => link.To == $"{node.Id}.question"))?.Id;

    // The run's control is reachable from before its first event until its events end, however they end.
    private static async IAsyncEnumerable<RunEvent> Controlled(
        RunJob job, RunControl control, IAsyncEnumerable<RunEvent> events, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        job.Attach(control);
        try
        {
            await foreach (var runEvent in events.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return runEvent;
            }
        }
        finally
        {
            job.Detach();
        }
    }

    // A run whose references are missing, whose tools aren't confirmed or that would send Confidential content outside
    // stops before it starts, the way the engine reports its own checks (FCH5001, FCH5002).
    private static async IAsyncEnumerable<RunEvent> Refuse(RunJob job, IReadOnlyList<ValidationIssue> issues)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield return new RunStarted(job.RunId, job.Workflow.Id);
        yield return new RunCompleted(RunStatus.Failed, issues, 0);
    }
}

/// <summary>
/// What the run service itself says about a run, as issues of its last event. The codes are the server's own
/// (FCH59xx): they describe how a run ended here, not a workflow, so they aren't among the workflow format's codes in
/// <c>NeuRail.Core</c>.
/// </summary>
internal static class RunIssues
{
    /// <summary>FCH5901: the server stopped or restarted while the run waited or ran (R8.15).</summary>
    public const string InterruptedCode = "FCH5901";

    /// <summary>FCH5902: the run stopped on an unexpected error on the server; the server's log has the reason.</summary>
    public const string ServerErrorCode = "FCH5902";

    /// <summary>The issue of a run the server stopped with.</summary>
    /// <returns>The issue.</returns>
    public static ValidationIssue Interrupted() => new(
        InterruptedCode, IssueSeverity.Error, "The server stopped or restarted while this ran, so it didn't finish.", "Run it again.");

    /// <summary>The issue of a run that stopped on an unexpected error.</summary>
    /// <returns>The issue.</returns>
    public static ValidationIssue ServerError() => new(
        ServerErrorCode, IssueSeverity.Error, "The run stopped on an unexpected error on the server.", "Run it again. If it stops again, the server's log has the reason.");
}

/// <summary>Log messages of <see cref="RunExecution"/> and <see cref="RunWorker"/>: ids only.</summary>
internal static partial class RunExecutionLog
{
    [LoggerMessage(EventId = 3004, Level = LogLevel.Error, Message = "Run {RunId} of project {ProjectId} stopped on an unexpected error")]
    public static partial void Failed(ILogger logger, Exception exception, Guid runId, Guid projectId);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Warning, Message = "{Count} runs were still going when the server stopped waiting for them")]
    public static partial void StillRunning(ILogger logger, int count);
}
