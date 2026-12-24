using System.Runtime.CompilerServices;
using System.Security.Claims;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Engine;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Runs: <c>POST /api/v1/projects/{id}/workflows/{workflowId}/runs</c> runs the workflow the editor sends, unsaved
/// changes included, and streams its <see cref="RunEvent"/>s as server-sent events (DEC-009, DEC-020), one JSON event
/// per <c>data:</c> line. Closing the connection cancels the run. Every run is stored for Executions (R1.41).
/// <c>POST …/check</c> is the Check button (R1.24, R1.58): the issues a run would raise, a cost estimate and the
/// widgets with a newer version, without running anything.
/// </summary>
internal static class RunEndpoints
{
    /// <summary>The longest workflow id the address accepts; ids have at most 64 characters.</summary>
    private const int MaxIdLength = 64;

    /// <summary>Maps the run and Check endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; a run's workflow may be as large as an imported project.</param>
    public static void MapRunEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/runs", RunAsync)
            .RequireRateLimiting(RateLimits.Runs)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/check", CheckAsync)
            .RequireRateLimiting(RateLimits.Check)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
    }

    private static async Task<Results<NotFound, ValidationProblem, ServerSentEventsResult<RunEvent>>> RunAsync(
        Guid id,
        string workflowId,
        RunRequestDto input,
        HttpContext context,
        NeuRailDbContext db,
        WorkflowRunner runner,
        NeuRailLimits limits,
        RunChecks checks,
        RunHistory history,
        RunChatSession chat,
        ChatMemory memory,
        IWidgetCatalog catalog,
        RunRegistry runs,
        Artifacts.ArtifactSweeper sweeper,
        EngineOptions engineOptions,
        TimeProvider time,
        WorkflowReading reading,
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure, _) = await ReadAsync(id, workflowId, input.Document, db, limits, reading, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        if (RunRequestGuard.Problem(input, workflow!, catalog) is { } problem)
        {
            return Problem(problem.Field, problem.Message);
        }

        // A run started in the editor with "Stop at breakpoints" pauses at its breakpoints (DEC-081, Q4); others never do.
        // A run with a widget that may ask before it acts (R7.7) has somebody to answer either way: the person who started it.
        var workspace = db.CurrentWorkspaceId!.Value;
        RunRegistry.Lease? lease = null;
        var stopsAtBreakpoints = input.StopAtBreakpoints && workflow!.Widgets.Any(widget => widget.Breakpoints is { Count: > 0 });
        if (stopsAtBreakpoints || workflow!.Widgets.Any(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.MayAsk(node.Properties)))
        {
            lease = runs.Reserve(workspace, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (lease is null)
            {
                return stopsAtBreakpoints
                    ? Problem("stopAtBreakpoints", $"You already have {limits.MaxControlledRunsPerUser} runs open that stop at breakpoints or may ask you something. Stop one of them, or run without stopping at breakpoints.")
                    : Problem("document", $"You already have {limits.MaxControlledRunsPerUser} runs open that may wait for you. Finish or stop one of them, then run again.");
            }
        }

        if (input.Chat is { } message)
        {
            chat.Start(message.Message.Trim(), message.History ?? []);
        }

        IReadOnlyList<ValidationIssue> issues;
        RunControl? control;
        try
        {
            issues = await checks.BeforeRunAsync(workflow!, id, configuration, cancellationToken);

            // Clamped so a misconfigured limit can't throw here or at the first pause (security review M12d).
            var pauseLimit = TimeSpan.FromMinutes(Math.Clamp(engineOptions.PauseLimitMinutes, 1, 1440));
            control = lease is not null && issues.Count == 0 ? new RunControl(time, pauseLimit) { StopsAtBreakpoints = stopsAtBreakpoints } : null;
        }
        catch
        {
            lease?.Dispose();
            throw;
        }

        if (control is null)
        {
            lease?.Dispose();
        }

        // Pinned sample data only for the editor's runs with Use pins on (DEC-091); published and API runs never ask.
        var pins = input.UsePins && issues.Count == 0 ? await PinEndpoints.ForRunAsync(db, id, workflowId, cancellationToken) : [];
        var projectName = await db.Projects.AsNoTracking().Where(row => row.Id == id).Select(row => row.Name).FirstAsync(cancellationToken);
        // Draft and plan preview only for the editor's runs (R3.20, DEC-089); this endpoint is the editor's.
        var (mode, sample) = RunModes.For(RunSource.Editor, input.Mode, input.Sample);
        var options = new RunOptions
        {
            Mode = mode,
            Sample = sample,
            UseCache = input.UseCache,
            Pins = pins,
            TargetWidgetId = input.TargetWidgetId,
            TargetMode = input.RunToHere ? RunTargetMode.RunToHere : RunTargetMode.RunThisStep,
            Scope = $"{id:N}/{workflowId}",
            WidgetTimeoutSeconds = configuration?.WidgetTimeoutSeconds,
            Inputs = input.Inputs ?? new Dictionary<string, string>(),
            Control = control,
            Project = new RunProject(id.ToString(), projectName, workflowId),
        };
        var events = issues.Count > 0
            ? Refuse(workflow!, issues)
            : runner.RunAsync(workflow!, workspace.ToString(), options, context.RequestAborted);
        if (control is not null)
        {
            // Held for the run control endpoints while the stream is open; the run still belongs to this request.
            events = runs.TrackAsync(lease!, control, events, context.RequestAborted, new RunSubject(workflow!, id, configuration));
        }
        if (input.Chat is { ConversationId: { } conversationId })
        {
            // Memory (R2.7): the answered turn is remembered only if the user has Memory on when it arrives.
            events = memory.RememberAsync(context.User, id, conversationId, chat.Message, events, context.RequestAborted);
        }

        // Once the run's events are out, its workspace's artifacts are cleaned up when due (DEC-092).
        events = sweeper.AfterRunAsync(workspace, events, context.RequestAborted);
        var caller = ApiEndpoints.Actor(context);

        // If the run's start can't be recorded the events are never read, so the place a paused run holds is freed here.
        void Abandon()
        {
            if (control is not null)
            {
                lease?.Dispose();
                control.Dispose();
            }
        }

        var actor = new RunActor(caller.UserId, ApiEndpoints.IsAdministrator(context.User), Infrastructure.Audit.RunTriggers.Editor);
        return TypedResults.ServerSentEvents(history.RecordAsync(id, workflow!, input.TargetWidgetId, events, actor, Abandon, context.RequestAborted));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<CheckResultDto>>> CheckAsync(
        Guid id,
        string workflowId,
        CheckRequestDto input,
        NeuRailDbContext db,
        IWidgetCatalog catalog,
        NeuRailLimits limits,
        RunChecks checks,
        CostEstimator estimator,
        WorkflowReading reading,
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure, upgraded) = await ReadAsync(id, workflowId, input.Document, db, limits, reading, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        // Check lists what the read upgraded, in the migration's words (R4.17), before its own findings.
        // The answer keeps Check's cap on issues (docs/SECURITY.md, input and output).
        List<ValidationIssue> issues = [.. upgraded, .. await checks.CheckAsync(workflow!, id, configuration, cancellationToken)];
        ProjectReadOptions.Default.CapIssues(issues);
        var estimate = await estimator.EstimateAsync(id, workflow!, configuration, cancellationToken);

        // The canvas sends the versions it shows; a widget type with a newer version can be upgraded (R1.24).
        var upgrades = input.Document.Widgets
            .Where(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && node.Version < descriptor.Version)
            .Select(node => new WidgetUpgradeDto(node.Id, node.Version, catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.Version : node.Version))
            .ToList();
        return TypedResults.Ok(new CheckResultDto(
            [.. issues.Select(issue => CheckIssueDto.Of(workflow!, issue))],
            estimate,
            upgrades));
    }

    // The same checks as a save: what can't be saved can't run or be checked either. Older widgets are upgraded first
    // (DEC-099), as when a stored workflow opens, so a document from before a widget's new version still runs.
    private static async Task<(WorkflowDocument? Workflow, ProjectConfiguration? Configuration, Failure? Failure, IReadOnlyList<ValidationIssue> Upgraded)> ReadAsync(
        Guid id, string workflowId, WorkflowDocument? document, NeuRailDbContext db, NeuRailLimits limits, WorkflowReading reading, CancellationToken cancellationToken)
    {
        if (workflowId.Length > MaxIdLength
            || !await db.Workflows.AsNoTracking().AnyAsync(row => row.ProjectId == id && row.WorkflowId == workflowId, cancellationToken))
        {
            return (null, null, new Failure(TypedResults.NotFound()), []);
        }

        if (document is null)
        {
            return (null, null, new Failure(Problem("document", "Send the workflow.")), []);
        }

        if (document.Id != workflowId)
        {
            return (null, null, new Failure(Problem("document.id", $"The workflow's id must be \"{workflowId}\", as in the address.")), []);
        }

        var read = WorkflowSerializer.Read(WorkflowSerializer.Write(document), reading.Options(limits.ImportBytes));
        if (read.Workflow is not { } workflow)
        {
            var error = read.Issues.First(issue => issue.Severity == IssueSeverity.Error);
            return (null, null, new Failure(Problem("document" + (error.Path is { Length: > 0 } path ? "." + path : string.Empty), $"{error.Message} {error.Recommendation}".Trim())), []);
        }

        var configuration = ProjectConfigurations.Read(
            await db.Projects.AsNoTracking().Where(row => row.Id == id).Select(row => row.Configuration).FirstOrDefaultAsync(cancellationToken));
        return (workflow, configuration, null, [.. read.Issues.Where(issue => issue.Code == IssueCodes.WidgetMigrated)]);
    }

    // A run whose references are missing, whose tools aren't confirmed or that would send Confidential content outside
    // stops before it starts, the way the engine reports its own checks (FCH5001, FCH5002).
    private static async IAsyncEnumerable<RunEvent> Refuse(WorkflowDocument workflow, IReadOnlyList<ValidationIssue> issues, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        yield return new RunStarted(Guid.NewGuid().ToString("N"), workflow.Id);
        yield return new RunCompleted(RunStatus.Failed, issues, 0);
    }

    private static ValidationProblem Problem(string field, string message) => ApiEndpoints.FieldProblem(field, message, "The workflow can't run.");

    /// <summary>Why a request's workflow can't be read: a 404 or a 400.</summary>
    /// <param name="Result">The answer to send.</param>
    private sealed record Failure(IResult Result);
}
