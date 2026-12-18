using System.Runtime.CompilerServices;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.References;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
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
            .RequireRateLimiting(RateLimits.Runs)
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
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure) = await ReadAsync(id, workflowId, input.Document, db, limits, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        if (input.Chat is { } message)
        {
            if (string.IsNullOrWhiteSpace(message.Message) || message.Message.Length > ChatRequestDto.MaxMessageLength)
            {
                return Problem("chat.message", $"Write a message of at most {ChatRequestDto.MaxMessageLength:N0} characters.");
            }

            var turns = message.History ?? [];
            if (turns.Count > ChatRequestDto.MaxTurns
                || turns.Any(turn => turn is null || turn.Question is null || turn.Answer is null
                    || turn.Question.Length > ChatRequestDto.MaxTurnLength || turn.Answer.Length > ChatRequestDto.MaxTurnLength))
            {
                return Problem("chat.history", $"Send at most {ChatRequestDto.MaxTurns} earlier turns of at most {ChatRequestDto.MaxTurnLength:N0} characters each.");
            }

            chat.Start(message.Message.Trim(), turns);
        }

        if (input.TargetWidgetId is { } target && !workflow!.Widgets.Any(widget => widget.Id == target))
        {
            return Problem("targetWidgetId", $"The workflow has no widget \"{target}\".");
        }

        if (RunInputProblem(input.Inputs, workflow!, catalog) is { } inputProblem)
        {
            return Problem("inputs", inputProblem);
        }

        var issues = await checks.BeforeRunAsync(workflow!, id, configuration, cancellationToken);
        var workspaceId = db.CurrentWorkspaceId!.Value.ToString();
        var options = new RunOptions
        {
            UseCache = input.UseCache,
            TargetWidgetId = input.TargetWidgetId,
            WidgetTimeoutSeconds = configuration?.WidgetTimeoutSeconds,
            Inputs = input.Inputs ?? new Dictionary<string, string>(),
        };
        var events = issues.Count > 0
            ? Refuse(workflow!, issues)
            : runner.RunAsync(workflow!, workspaceId, options, context.RequestAborted);
        if (input.Chat is { ConversationId: { } conversationId })
        {
            // Memory (R2.7): the answered turn is remembered only if the user has Memory on when it arrives.
            events = memory.RememberAsync(context.User, id, conversationId, chat.Message, events, context.RequestAborted);
        }

        return TypedResults.ServerSentEvents(history.RecordAsync(id, workflow!, input.TargetWidgetId, events, context.RequestAborted));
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
        CancellationToken cancellationToken)
    {
        var (workflow, configuration, failure) = await ReadAsync(id, workflowId, input.Document, db, limits, cancellationToken);
        if (failure is not null)
        {
            return failure.Result is NotFound notFound ? notFound : (ValidationProblem)failure.Result;
        }

        var issues = await checks.CheckAsync(workflow!, id, configuration, cancellationToken);
        var estimate = await estimator.EstimateAsync(id, workflow!, configuration, cancellationToken);

        // The canvas sends the versions it shows; a widget type with a newer version can be upgraded (R1.24).
        var upgrades = input.Document.Widgets
            .Where(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && node.Version < descriptor.Version)
            .Select(node => new WidgetUpgradeDto(node.Id, node.Version, catalog.TryGetDescriptor(node.Type, out var descriptor) ? descriptor.Version : node.Version))
            .ToList();
        return TypedResults.Ok(new CheckResultDto(
            [.. issues.Select(issue => new CheckIssueDto(RunChecks.WidgetOf(workflow!, issue.Path), issue))],
            estimate,
            upgrades));
    }

    // The same checks as a save: what can't be saved can't run or be checked either.
    private static async Task<(WorkflowDocument? Workflow, ProjectConfiguration? Configuration, Failure? Failure)> ReadAsync(
        Guid id, string workflowId, WorkflowDocument? document, NeuRailDbContext db, NeuRailLimits limits, CancellationToken cancellationToken)
    {
        if (workflowId.Length > MaxIdLength
            || !await db.Workflows.AsNoTracking().AnyAsync(row => row.ProjectId == id && row.WorkflowId == workflowId, cancellationToken))
        {
            return (null, null, new Failure(TypedResults.NotFound()));
        }

        if (document is null)
        {
            return (null, null, new Failure(Problem("document", "Send the workflow.")));
        }

        if (document.Id != workflowId)
        {
            return (null, null, new Failure(Problem("document.id", $"The workflow's id must be \"{workflowId}\", as in the address.")));
        }

        var read = WorkflowSerializer.Read(WorkflowSerializer.Write(document), new ProjectReadOptions { MaxBytes = limits.ImportBytes });
        if (read.Workflow is not { } workflow)
        {
            var error = read.Issues.First(issue => issue.Severity == IssueSeverity.Error);
            return (null, null, new Failure(Problem("document" + (error.Path is { Length: > 0 } path ? "." + path : string.Empty), $"{error.Message} {error.Recommendation}".Trim())));
        }

        var configuration = ProjectConfigurations.Read(
            await db.Projects.AsNoTracking().Where(row => row.Id == id).Select(row => row.Configuration).FirstOrDefaultAsync(cancellationToken));
        return (workflow, configuration, null);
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

    // Run inputs (R2.15, DEC-074): few, short, free of references, and each one a Start widget of the workflow asks
    // for. The types are Start's to check, where the run shows the failure on the widget.
    private static string? RunInputProblem(IReadOnlyDictionary<string, string>? inputs, WorkflowDocument workflow, IWidgetCatalog catalog)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return null;
        }

        if (inputs.Count > RunInput.MaxInputs)
        {
            return $"Send at most {RunInput.MaxInputs} run inputs.";
        }

        var declared = workflow.Widgets
            .SelectMany(node => catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.IsStarter
                ? descriptor.VariableNames(node.Properties)
                : [])
            .ToHashSet(ReferenceNames.Comparer);
        var seen = new HashSet<string>(ReferenceNames.Comparer);
        foreach (var (name, value) in inputs)
        {
            if (!ReferenceNames.IsValid(name) || !seen.Add(name))
            {
                return "Each run input needs a valid name, given once.";
            }

            if (!declared.Contains(name))
            {
                return $"No Start widget asks for the run input \"{name}\".";
            }

            if (value is null || value.Length > RunInput.MaxValueLength || ReferenceSyntax.FindAny(value) is not null)
            {
                return $"The run input \"{name}\" needs a value of at most {RunInput.MaxValueLength:N0} characters, without references.";
            }
        }

        return null;
    }

    private static ValidationProblem Problem(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, title: "The workflow can't run.");

    /// <summary>Why a request's workflow can't be read: a 404 or a 400.</summary>
    /// <param name="Result">The answer to send.</param>
    private sealed record Failure(IResult Result);
}
