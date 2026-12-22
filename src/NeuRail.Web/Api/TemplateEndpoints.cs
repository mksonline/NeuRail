using System.Text.Json;
using NeuRail.Core.Catalog;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The Marketplace and Save as template (R1.42): <c>/api/v1/templates</c> lists NeuRail's starters and the
/// workspace's own templates; <c>POST /api/v1/projects/{id}/template</c> saves a project's workflows as a template,
/// without files, secrets or run history; <c>POST /api/v1/templates/{id}/use</c> makes a new project from one the way
/// Import does; the workspace's own templates can be deleted, the starters can't.
/// </summary>
internal static class TemplateEndpoints
{
    /// <summary>The most templates a workspace may save.</summary>
    public const int MaxPerWorkspace = 200;

    /// <summary>The longest template id the address accepts: a starter's name or a GUID.</summary>
    private const int MaxIdLength = 64;

    /// <summary>Maps the template endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapTemplateEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/templates", ListAsync);
        api.MapPost("/projects/{id:guid}/template", SaveAsync);
        api.MapPost("/templates/{id}/use", UseAsync).RequireRateLimiting(RateLimits.Import);
        api.MapDelete("/templates/{id:guid}", DeleteAsync);
    }

    private static async Task<Ok<List<TemplateDto>>> ListAsync(string? search, string? category, NeuRailDbContext db, IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        // The documents stay in the database: each tile's widgets were stored with the template.
        var own = await db.Templates.AsNoTracking()
            .OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Title)
            .Select(row => new { row.Id, row.Title, row.Description, row.Category, row.Widgets, row.CreatedAt })
            .ToListAsync(cancellationToken);
        var all = StarterTemplates.All.Select(starter => new TemplateDto(starter.Id, starter.Title, starter.Description, starter.Category, true, Widgets(starter.Text, catalog), null))
            .Concat(own.Select(row => new TemplateDto(
                row.Id.ToString(), row.Title, row.Description, row.Category, false, ReadWidgets(row.Widgets), ApiEndpoints.Utc(row.CreatedAt))));
        var text = search?.Trim();
        var wanted = category?.Trim();
        return TypedResults.Ok(all
            .Where(template => string.IsNullOrEmpty(text) || new[] { template.Title, template.Description, template.Category }.Any(field => field?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))
            .Where(template => string.IsNullOrEmpty(wanted) || string.Equals(template.Category, wanted, StringComparison.OrdinalIgnoreCase))
            .ToList());
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Created<TemplateDto>>> SaveAsync(
        Guid id,
        TemplateInputDto input,
        HttpContext context,
        NeuRailDbContext db,
        AuditLog audit,
        IWidgetCatalog catalog,
        NeuRailLimits limits,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (await db.Projects.AsNoTracking().Include(row => row.Workflows).FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is not { } project)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        var title = input.Title?.Trim() ?? string.Empty;
        if (title.Length is 0 or > Template.MaxTitleLength)
        {
            errors["title"] = [$"Give the template a title of 1 to {Template.MaxTitleLength} characters."];
        }

        if (input.Description?.Trim().Length > Template.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {Template.MaxDescriptionLength} characters."];
        }

        if (input.Category?.Trim().Length > Template.MaxCategoryLength)
        {
            errors["category"] = [$"Keep the category to {Template.MaxCategoryLength} characters."];
        }

        await ApiEndpoints.CheckCapAsync(db.Templates, MaxPerWorkspace, "templates", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: "The template can't be saved.");
        }

        if (ProjectTransferEndpoints.DocumentOf(project, timeProvider) is not { } document)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored workflow can't be read.",
                detail: "A workflow of this project was changed outside NeuRail and has errors, so it can't become a template.");
        }

        // A key typed into a property would be copied into the template as plain text (DEC-109), as into an export.
        if (ProjectTransferEndpoints.SecretsIn(document) is { Count: > 0 } secrets)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The template wasn't saved: a property holds what looks like a secret.",
                detail: $"{string.Join(" ", secrets.Take(ProjectTransferEndpoints.MaxSecretsListed).Select(issue => issue.Message))} {SecretProperties.Recommendation}");
        }

        // A template carries the workflows and their settings by name only: no files, no secrets (workflows hold only
        // $api: names), and no run history.
        var description = ApiEndpoints.Optional(input.Description);
        var category = ApiEndpoints.Optional(input.Category);
        var text = ProjectSerializer.Write(document with
        {
            Name = title,
            Description = description,
            Category = category,
            Workflows = [.. document.Workflows.Select(workflow => WorkflowReferences.RemoveFiles(workflow, catalog))],
        });

        // Use imports the template, so one larger than an import could never be used.
        if (System.Text.Encoding.UTF8.GetByteCount(text) > limits.ImportBytes)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["project"] = [$"The project is larger than the {limits.ImportBytes / 1024} KB a template can hold. Remove some widgets or long texts first."] },
                title: "The template can't be saved.");
        }

        var widgets = Widgets(text, catalog);
        var template = new Template
        {
            Id = Guid.NewGuid(),
            Title = title,
            Description = description,
            Category = category,
            Document = text,
            Widgets = JsonSerializer.Serialize(widgets, JsonSerializerOptions.Web),
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
        };
        db.Templates.Add(template);
        await AuditAsync(AuditEventTypes.TemplateSaved, template, context, db, audit, cancellationToken);
        return TypedResults.Created(
            $"/api/v1/templates/{template.Id}",
            new TemplateDto(template.Id.ToString(), title, description, category, false, widgets, ApiEndpoints.Utc(template.CreatedAt)));
    }

    private static async Task<Results<NotFound, Ok<ImportResultDto>>> UseAsync(
        string id,
        HttpContext context,
        NeuRailDbContext db,
        IWidgetCatalog catalog,
        WorkflowValidator validator,
        NeuRailLimits limits,
        AuditLog audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        string? text = null;
        if (id.Length <= MaxIdLength)
        {
            text = StarterTemplates.All.FirstOrDefault(starter => starter.Id == id)?.Text
                ?? (Guid.TryParse(id, out var guid)
                    ? await db.Templates.AsNoTracking().Where(row => row.Id == guid).Select(row => row.Document).FirstOrDefaultAsync(cancellationToken)
                    : null);
        }

        // Missing credentials, stores or variables are warnings: the project is made, and the editor shows what to set.
        return text is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await ProjectTransferEndpoints.ImportTextAsync(text, true, true, null, context, db, catalog, validator, limits, audit, timeProvider, cancellationToken));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var template = await db.Templates.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (template is null)
        {
            return TypedResults.NotFound();
        }

        db.Templates.Remove(template);
        await AuditAsync(AuditEventTypes.TemplateDeleted, template, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The audit write saves the pending change with it.
    private static Task AuditAsync(string type, Template template, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, $"{template.Title} ({template.Id})", actor.IpAddress), cancellationToken);
    }

    private static IReadOnlyList<ProjectWidgetDto> ReadWidgets(string json) =>
        JsonSerializer.Deserialize<List<ProjectWidgetDto>>(json, JsonSerializerOptions.Web) ?? [];

    private static IReadOnlyList<ProjectWidgetDto> Widgets(string text, IWidgetCatalog catalog) =>
        ProjectSerializer.Read(text).Project is { } project
            ? ProjectWidgets.Of(project.Workflows, catalog)
            : [];
}
