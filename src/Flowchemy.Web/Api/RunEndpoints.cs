using System.Runtime.CompilerServices;
using Flowchemy.Core.Catalog;
using Flowchemy.Core.Model;
using Flowchemy.Core.Runs;
using Flowchemy.Core.Serialization;
using Flowchemy.Core.Validation;
using Flowchemy.Engine;
using Flowchemy.Infrastructure.Credentials;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Readiness;
using Flowchemy.Infrastructure.Tools;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Flowchemy.Web.Api;

/// <summary>
/// Runs: <c>POST /api/v1/projects/{id}/workflows/{workflowId}/runs</c> runs the workflow the editor sends, unsaved
/// changes included, and streams its <see cref="RunEvent"/>s as server-sent events (DEC-009, DEC-020), one JSON event
/// per <c>data:</c> line. Closing the connection cancels the run.
/// </summary>
internal static class RunEndpoints
{
    /// <summary>The longest workflow id the address accepts; ids have at most 64 characters.</summary>
    private const int MaxIdLength = 64;

    /// <summary>Maps the run endpoint.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; a run's workflow may be as large as an imported project.</param>
    public static void MapRunEndpoints(this RouteGroupBuilder api, FlowchemyLimits limits) =>
        api.MapPost("/projects/{id:guid}/workflows/{workflowId}/runs", RunAsync)
            .RequireRateLimiting(RateLimits.Runs)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));

    private static async Task<Results<NotFound, ValidationProblem, ServerSentEventsResult<RunEvent>>> RunAsync(
        Guid id,
        string workflowId,
        RunRequestDto input,
        HttpContext context,
        FlowchemyDbContext db,
        IWidgetCatalog catalog,
        WorkflowRunner runner,
        FlowchemyLimits limits,
        CredentialService credentials,
        ToolRunGate gate,
        IOptions<ToolOptions> toolOptions,
        EnvironmentDetector environment,
        CancellationToken cancellationToken)
    {
        if (workflowId.Length > MaxIdLength
            || !await db.Workflows.AsNoTracking().AnyAsync(row => row.ProjectId == id && row.WorkflowId == workflowId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var configuration = ProjectConfigurations.Read(
            await db.Projects.AsNoTracking().Where(row => row.Id == id).Select(row => row.Configuration).FirstOrDefaultAsync(cancellationToken));

        if (input.Document is null)
        {
            return Problem("document", "Send the workflow.");
        }

        if (input.Document.Id != workflowId)
        {
            return Problem("document.id", $"The workflow's id must be \"{workflowId}\", as in the address.");
        }

        // The same checks as a save: what can't be saved can't run either.
        var read = WorkflowSerializer.Read(WorkflowSerializer.Write(input.Document), new ProjectReadOptions { MaxBytes = limits.ImportBytes });
        if (read.Workflow is not { } workflow)
        {
            var error = read.Issues.First(issue => issue.Severity == IssueSeverity.Error);
            return Problem("document" + (error.Path is { Length: > 0 } path ? "." + path : string.Empty), $"{error.Message} {error.Recommendation}".Trim());
        }

        if (input.TargetWidgetId is { } target && !workflow.Widgets.Any(widget => widget.Id == target))
        {
            return Problem("targetWidgetId", $"The workflow has no widget \"{target}\".");
        }

        var references = await WorkflowReferences.CheckAsync(workflow, catalog, db, IssueSeverity.Error, string.Empty, cancellationToken, configuration);
        references.AddRange(await RunGuards.ToolsAsync(workflow, catalog, db, id, toolOptions.Value, gate, cancellationToken));
        references.AddRange(await RunGuards.ConfidentialAsync(workflow, catalog, db, credentials, configuration, environment, IssueSeverity.Error, cancellationToken));
        var workspaceId = db.CurrentWorkspaceId!.Value.ToString();
        var options = new RunOptions
        {
            UseCache = input.UseCache,
            TargetWidgetId = input.TargetWidgetId,
            WidgetTimeoutSeconds = configuration?.WidgetTimeoutSeconds,
        };
        var events = references.Count > 0
            ? Refuse(workflow, references)
            : runner.RunAsync(workflow, workspaceId, options, context.RequestAborted);
        return TypedResults.ServerSentEvents(events);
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

    private static ValidationProblem Problem(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, title: "The workflow can't run.");
}
