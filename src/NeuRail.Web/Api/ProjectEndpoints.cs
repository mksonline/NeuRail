using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>Projects of the current workspace: <c>/api/v1/projects</c> (R1.13), listed a page at a time (DEC-029).</summary>
internal static class ProjectEndpoints
{
    /// <summary>The most projects a workspace may have.</summary>
    public const int MaxPerWorkspace = 1000;

    /// <summary>Maps the project endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapProjectEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/projects", ListAsync);
        api.MapGet("/projects/categories", CategoriesAsync);
        api.MapPut("/projects/{id:guid}/configuration", ConfigureAsync).RequireRateLimiting(Hosting.RateLimits.Save);
        // A new project writes an audit row that is never pruned, so creating counts like an import (security review, Iteration 4 close).
        api.MapPost("/projects", CreateAsync).RequireRateLimiting(Hosting.RateLimits.Import);
        api.MapGet("/projects/{id:guid}", GetAsync);
        api.MapPut("/projects/{id:guid}", UpdateAsync).RequireRateLimiting(Hosting.RateLimits.Save);
        api.MapDelete("/projects/{id:guid}", DeleteAsync);
    }

    /// <summary>The API form of a project.</summary>
    /// <param name="project">The project.</param>
    /// <param name="workflows">Its workflows, to list the widgets it uses.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="names">The workspace's user names by user id, for who last updated it (R4.11); without them it is unknown.</param>
    /// <param name="reading">The migrations a stored workflow opens with, so a widget that became another shows its successor.</param>
    /// <returns>The project for the browser.</returns>
    public static ProjectDto ToDto(Project project, IEnumerable<ProjectWorkflow> workflows, IWidgetCatalog catalog, IReadOnlyDictionary<string, string>? names = null, WorkflowReading? reading = null) => new(
        project.Id,
        project.Name,
        project.Description,
        ApiEndpoints.Utc(project.CreatedAt),
        ApiEndpoints.Utc(project.UpdatedAt),
        ProjectWidgets.Of(workflows, catalog, reading),
        project.Category,
        ProjectConfigurations.Read(project.Configuration))
    {
        UpdatedBy = project.UpdatedBy is { } userId ? names?.GetValueOrDefault(userId) : null,
        Workflows = ProjectWidgets.Names(workflows),
    };

    /// <summary>The API form of one project, with the name of who last updated it.</summary>
    /// <param name="project">The project.</param>
    /// <param name="workflows">Its workflows.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <param name="reading">The migrations a stored workflow opens with.</param>
    /// <returns>The project for the browser.</returns>
    public static async Task<ProjectDto> ToDtoAsync(Project project, IEnumerable<ProjectWorkflow> workflows, IWidgetCatalog catalog, NeuRailDbContext db, CancellationToken cancellationToken, WorkflowReading? reading = null) =>
        ToDto(project, workflows, catalog, await UserNames.OfAsync(db, [project.UpdatedBy], cancellationToken), reading);

    // The categories already in use, for the project dialog's suggestions (R1.13).
    private static async Task<Ok<IReadOnlyList<string>>> CategoriesAsync(NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var categories = await db.Projects.AsNoTracking().Where(project => project.Category != null).Select(project => project.Category!).ToListAsync(cancellationToken);
        return TypedResults.Ok<IReadOnlyList<string>>([.. categories.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]);
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<ProjectDto>>> ConfigureAsync(
        Guid id, ProjectConfiguration input, HttpContext context, NeuRailDbContext db, IWidgetCatalog catalog, WorkflowReading reading, Engine.EngineOptions engine, AuditLog audit,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var project = await db.Projects.Include(row => row.Workflows).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (project is null)
        {
            return TypedResults.NotFound();
        }

        if (ProjectConfigurations.Validate(input, engine.WidgetTimeoutSeconds) is { Count: > 0 } errors)
        {
            return TypedResults.ValidationProblem(errors, title: "The configuration has problems.");
        }

        project.Configuration = ProjectConfigurations.Write(input);
        project.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        project.UpdatedBy = ApiEndpoints.Actor(context).UserId;

        // The event is saved with the change it describes (R4.10).
        await audit.WriteAsync(ApiEndpoints.Lifecycle(AuditEventTypes.ProjectUpdated, context, db, project.Id.ToString(), new() { ["change"] = "configuration" }), cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(project, project.Workflows, catalog, db, cancellationToken, reading));
    }

    // Only the served page's workflows are loaded, to list the widgets each project uses.
    private static async Task<Results<ValidationProblem, Ok<ProjectPageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, IWidgetCatalog catalog, WorkflowReading reading, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "projects") is { } problem)
        {
            return problem;
        }

        var (items, total, served, size) = await ListPaging.PageAsync(
            db.Projects,
            search,
            project => [project.Name, project.Description, project.Category],
            rows => rows.OrderByDescending(project => project.UpdatedAt).ThenBy(project => project.Name, StringComparer.OrdinalIgnoreCase).ThenBy(project => project.Id),
            page,
            pageSize,
            cancellationToken);
        var ids = items.Select(project => project.Id).ToList();
        var workflows = (await db.Workflows.AsNoTracking().Where(workflow => ids.Contains(workflow.ProjectId)).ToListAsync(cancellationToken))
            .ToLookup(workflow => workflow.ProjectId);
        var names = await UserNames.OfAsync(db, items.Select(project => project.UpdatedBy), cancellationToken);
        return TypedResults.Ok(new ProjectPageDto([.. items.Select(project => WithoutVariables(ToDto(project, workflows[project.Id], catalog, names, reading)))], total, served, size));
    }

    // A project's variables can be a megabyte, and no list shows them: GET /projects/{id} has them.
    private static ProjectDto WithoutVariables(ProjectDto project) =>
        project.Configuration?.Variables is null ? project : project with { Configuration = project.Configuration with { Variables = null } };

    private static async Task<Results<NotFound, Ok<ProjectDto>>> GetAsync(Guid id, NeuRailDbContext db, IWidgetCatalog catalog, WorkflowReading reading, CancellationToken cancellationToken) =>
        await db.Projects.AsNoTracking().Include(row => row.Workflows).FirstOrDefaultAsync(project => project.Id == id, cancellationToken) is { } project
            ? TypedResults.Ok(await ToDtoAsync(project, project.Workflows, catalog, db, cancellationToken, reading))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<ProjectDto>>> CreateAsync(
        ProjectInputDto input, HttpContext context, NeuRailDbContext db, IWidgetCatalog catalog, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var errors = Validate(input);
        await ApiEndpoints.CheckCapAsync(db.Projects, MaxPerWorkspace, "projects", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return Problem(errors);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = ApiEndpoints.Actor(context).UserId;
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Name = input.Name.Trim(),
            Description = ApiEndpoints.Optional(input.Description),
            Category = ApiEndpoints.Optional(input.Category),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId,
            UpdatedBy = userId,
        };
        project.Workflows.Add(WorkflowRows.New(
            project.Id, WorkflowDocument.MainId, WorkflowSerializer.Write(new WorkflowDocument { Id = WorkflowDocument.MainId, Name = "Main" }), now, userId));
        db.Projects.Add(project);
        await audit.WriteAsync(ApiEndpoints.Lifecycle(AuditEventTypes.ProjectCreated, context, db, project.Id.ToString(), new() { ["via"] = "new" }), cancellationToken);
        return TypedResults.Created($"/api/v1/projects/{project.Id}", await ToDtoAsync(project, project.Workflows, catalog, db, cancellationToken));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<ProjectDto>>> UpdateAsync(
        Guid id, ProjectInputDto input, HttpContext context, NeuRailDbContext db, IWidgetCatalog catalog, WorkflowReading reading, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var project = await db.Projects.Include(row => row.Workflows).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (project is null)
        {
            return TypedResults.NotFound();
        }

        if (Validate(input) is { Count: > 0 } errors)
        {
            return Problem(errors);
        }

        project.Name = input.Name.Trim();
        project.Description = ApiEndpoints.Optional(input.Description);
        project.Category = ApiEndpoints.Optional(input.Category);
        project.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        project.UpdatedBy = ApiEndpoints.Actor(context).UserId;
        await audit.WriteAsync(ApiEndpoints.Lifecycle(AuditEventTypes.ProjectUpdated, context, db, project.Id.ToString(), new() { ["change"] = "details" }), cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(project, project.Workflows, catalog, db, cancellationToken, reading));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, WorkspaceFileStore files, FileArtifactStore artifacts, AuditLog audit, Runs.RunQueue runs,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects.Include(row => row.Files).FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (project is null)
        {
            return TypedResults.NotFound();
        }

        // Its runs that wait or run stop first (DEC-154): a deleted project's run doesn't go on working or writing files.
        await runs.StopProjectAsync(project.WorkspaceId, id, TimeSpan.FromSeconds(5));

        var stored = project.Files.ToList();
        db.Projects.Remove(project);
        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.ProjectDeleted, actor.UserId, db.CurrentWorkspaceId, project.Name), cancellationToken);
        files.DeleteContent(stored);

        // Its artifact catalog rows went with it; its artifact folders go too (DEC-092).
        artifacts.DeleteProjectFolders(db.CurrentWorkspaceId!.Value, id);
        return TypedResults.NoContent();
    }

    private static ValidationProblem Problem(Dictionary<string, string[]> errors) => TypedResults.ValidationProblem(errors, title: "The project has problems.");

    private static Dictionary<string, string[]> Validate(ProjectInputDto input)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.Name?.Trim() is not { Length: > 0 and <= Project.MaxNameLength })
        {
            errors["name"] = [$"Enter a name of 1 to {Project.MaxNameLength} characters."];
        }

        if (input.Description?.Length > Project.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {Project.MaxDescriptionLength} characters."];
        }

        if (input.Category?.Trim().Length > Project.MaxCategoryLength)
        {
            errors["category"] = [$"Keep the category to {Project.MaxCategoryLength} characters."];
        }

        return errors;
    }
}
