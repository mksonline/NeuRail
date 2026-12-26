using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// A project's workflows for the editor: <c>/api/v1/projects/{id}/workflows/{workflowId}</c>. Saves are checked
/// against the stored version (optimistic concurrency, R1.14), validated by Core's <see cref="WorkflowSerializer"/>
/// and stored in its canonical form (DEC-006). A save whose content changed makes the workflow's next version (R8.4).
/// </summary>
internal static class WorkflowEndpoints
{
    /// <summary>Maps the workflow endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; a saved workflow may be as large as an imported project.</param>
    public static void MapWorkflowEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapPost("/projects/{id:guid}/workflows", CreateAsync).RequireRateLimiting(Hosting.RateLimits.Save);
        api.MapGet("/projects/{id:guid}/workflows/{workflowId}", GetAsync);
        api.MapPut("/projects/{id:guid}/workflows/{workflowId}", SaveAsync)
            .RequireRateLimiting(Hosting.RateLimits.Save)
            .WithMetadata(new RequestSizeLimitAttribute(limits.ImportBytes));
    }

    // Another workflow of the project (R10.7): empty, with an id of its own. It shares the project's agents and variables.
    private static async Task<Results<NotFound, ValidationProblem, Created<ProjectWorkflowDto>>> CreateAsync(
        Guid id, WorkflowCreateDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await db.Projects.FirstOrDefaultAsync(project => project.Id == id, cancellationToken) is not { } project)
        {
            return TypedResults.NotFound();
        }

        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > WorkflowCreateDto.MaxNameLength || name.Any(char.IsControl))
        {
            return Problem(new() { ["name"] = [$"Give the workflow a name of 1 to {WorkflowCreateDto.MaxNameLength} characters on one line."] });
        }

        var ids = await db.Workflows.AsNoTracking().Where(row => row.ProjectId == id).Select(row => row.WorkflowId).ToListAsync(cancellationToken);
        if (ids.Count >= ProjectReadOptions.DefaultMaxWorkflows)
        {
            return Problem(new() { ["name"] = [$"A project holds at most {ProjectReadOptions.DefaultMaxWorkflows} workflows. Put this one into another project."] });
        }

        var workflowId = Enumerable.Range(2, ProjectReadOptions.DefaultMaxWorkflows + 1).Select(number => $"flow-{number}").First(candidate => !ids.Contains(candidate));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = ApiEndpoints.Actor(context).UserId;
        db.Workflows.Add(WorkflowRows.New(id, workflowId, WorkflowSerializer.Write(new WorkflowDocument { Id = workflowId, Name = name }), now, userId));
        project.UpdatedAt = now;
        project.UpdatedBy = userId;
        await audit.WriteAsync(ApiEndpoints.Lifecycle(AuditEventTypes.WorkflowSaved, context, db, $"{id}/{workflowId}", new() { ["version"] = 1, ["via"] = "new" }), cancellationToken);
        return TypedResults.Created($"/api/v1/projects/{id}/workflows/{workflowId}", new ProjectWorkflowDto(workflowId, name));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<WorkflowDto>>> GetAsync(
        Guid id, string workflowId, NeuRailDbContext db, WorkflowReading reading, CancellationToken cancellationToken)
    {
        if (await WorkflowRows.Of(db, id, workflowId).AsNoTracking().FirstOrDefaultAsync(cancellationToken) is not { } row)
        {
            return TypedResults.NotFound();
        }

        // Saves are validated, so only a document changed outside NeuRail can fail here; say so instead of a 500.
        var agents = ProjectConfigurations.Read(
            await db.Projects.AsNoTracking().Where(project => project.Id == id).Select(project => project.Configuration).FirstOrDefaultAsync(cancellationToken))?.Agents;
        var read = WorkflowSerializer.Read(row.Document, await reading.OptionsAsync(db, agents, ProjectReadOptions.DefaultMaxBytes, cancellationToken));
        return read.Workflow is { } document
            ? TypedResults.Ok(new WorkflowDto(row.Version, ApiEndpoints.Utc(row.UpdatedAt), document)
            {
                // No version change is silent (R4.17): the editor lists what opening upgraded, until it is saved.
                Upgrades = [.. read.Issues.Where(issue => issue.Code == Core.Validation.IssueCodes.WidgetMigrated).Select(issue => issue.In(document))],

                // The agents an upgrade made of widgets' own settings (DEC-172): the editor offers them, and Save stores them.
                Agents = read.Agents,
            })
            : TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored workflow can't be read.",
                detail: "The workflow stored for this project was changed outside NeuRail and has errors. Import a good copy of the project.");
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Ok<WorkflowSavedDto>>> SaveAsync(
        Guid id,
        string workflowId,
        WorkflowSaveDto input,
        HttpContext context,
        NeuRailDbContext db,
        NeuRailLimits limits,
        AuditLog audit,
        TimeProvider timeProvider,
        WorkflowReading reading,
        IWidgetCatalog catalog,
        CancellationToken cancellationToken)
    {
        if (await WorkflowRows.Of(db, id, workflowId).FirstOrDefaultAsync(cancellationToken) is not { } row
            || await db.Projects.FirstOrDefaultAsync(project => project.Id == id, cancellationToken) is not { } project)
        {
            return TypedResults.NotFound();
        }

        if (input.Document is null)
        {
            return Problem(new() { ["document"] = ["Send the workflow."] });
        }

        if (input.Document.Id != workflowId)
        {
            return Problem(new() { ["document.id"] = [$"The workflow's id must be \"{workflowId}\", as in the address."] });
        }

        var text = WorkflowSerializer.Write(input.Document);
        var read = WorkflowSerializer.Read(text, new ProjectReadOptions { MaxBytes = limits.ImportBytes });
        if (!read.Succeeded)
        {
            return Problem(read.Issues
                .Where(issue => issue.Severity == Core.Validation.IssueSeverity.Error)
                .GroupBy(issue => "document" + (issue.Path is { Length: > 0 } path ? "." + path : string.Empty))
                .ToDictionary(group => group.Key, group => group.Select(issue => $"{issue.Message} {issue.Recommendation}".Trim()).ToArray()));
        }

        if (row.Version != input.Version)
        {
            return Conflict();
        }

        // An upgrade that was shown when the workflow opened is stored now (DEC-104): the agents it made of widgets' own
        // settings join the project's, worked out again from the stored workflow and never taken from the request (DEC-172).
        var configuration = ProjectConfigurations.Read(project.Configuration);
        if (ProjectAgents.Missing(read.Workflow!, catalog, configuration?.Agents) is { Count: > 0 } missing)
        {
            var pending = await ProjectAgents.PendingAsync(db, reading, id, workflowId, configuration?.Agents, cancellationToken);
            var added = pending.Where(agent => missing.Contains(agent.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            if (added.Count > 0)
            {
                var stored = ProjectConfigurations.Write((configuration ?? new ProjectConfiguration()) with { Agents = ProjectAgents.Merge(configuration?.Agents, added) });
                if (stored is { Length: > Project.MaxConfigurationLength })
                {
                    return Problem(new() { ["document"] = ["The agents this upgrade makes don't fit into the project's configuration. Remove an agent or shorten its instructions in the Configuration, then save again."] });
                }

                project.Configuration = stored;
            }
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = ApiEndpoints.Actor(context).UserId;

        // A save whose content differs from the latest version makes the next one (R8.4), in the same write as the row.
        var made = await WorkflowVersions.ForSaveAsync(db, row, WorkflowVersions.HashOf(read.Workflow!), text, now, userId, null, cancellationToken);
        WorkflowRows.Save(row, text, now, userId);
        project.UpdatedAt = now;
        project.UpdatedBy = userId;
        try
        {
            // The event is saved with the workflow (R4.10): ids, the new version and the workflow's hash, never its content.
            await audit.WriteAsync(
                ApiEndpoints.Lifecycle(AuditEventTypes.WorkflowSaved, context, db, $"{id}/{workflowId}", new() { ["version"] = row.Version, ["hash"] = WorkflowHash.Of(text), ["number"] = made?.Number }),
                cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(exception))
        {
            // Another save took the same stored version, or the same version number, between the read and this write.
            return Conflict();
        }

        return TypedResults.Ok(new WorkflowSavedDto(row.Version, ApiEndpoints.Utc(now)));
    }

    private static ValidationProblem Problem(Dictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors, title: "The workflow has problems.");

    /// <summary>The answer to a save or a restore of a workflow that changed since the page loaded it.</summary>
    /// <returns>A 409.</returns>
    public static ProblemHttpResult Conflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The workflow changed elsewhere.",
        detail: "This workflow was saved from another tab or device after you opened it. Reload to see the latest version; your unsaved changes here would be lost.");
}
