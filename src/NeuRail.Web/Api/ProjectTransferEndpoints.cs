using System.Reflection;
using System.Text;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Moving projects in and out: export as <c>&lt;slug&gt;.flowchemy.json</c> (R1.31), import through the full pipeline
/// with its issue report (R1.32) and Duplicate (R1.35). Exports carry names of credentials, keys and stores, never
/// their values (R1.16).
/// </summary>
internal static class ProjectTransferEndpoints
{
    /// <summary>The application named in exports' <c>exportedBy</c>.</summary>
    private static readonly string ExportedBy = "NeuRail " + (typeof(ProjectTransferEndpoints).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev");

    /// <summary>Maps the export, import and duplicate endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <param name="limits">The configured limits; an import's text may be as large as <see cref="NeuRailLimits.ImportBytes"/>.</param>
    public static void MapProjectTransferEndpoints(this RouteGroupBuilder api, NeuRailLimits limits)
    {
        api.MapGet("/projects/{id:guid}/export", ExportAsync).RequireRateLimiting(RateLimits.Export);

        // JSON escaping can make the request larger than the file itself; the file's own size is checked when read.
        api.MapPost("/projects/import", ImportAsync)
            .RequireRateLimiting(RateLimits.Import)
            .WithMetadata(new RequestSizeLimitAttribute(2L * limits.ImportBytes + 1024));
        // A duplicate copies the project's files and writes an audit row that is never pruned (security review, Iteration 4 close).
        api.MapPost("/projects/{id:guid}/duplicate", DuplicateAsync).RequireRateLimiting(RateLimits.Import);
    }

    /// <summary>The file name of an export: the project name in lowercase letters, digits and dashes.</summary>
    /// <param name="name">The project name.</param>
    /// <returns>For example <c>hello-world.flowchemy.json</c>.</returns>
    public static string FileName(string name)
    {
        var slug = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var text = slug.ToString().Trim('-');
        text = text.Length > 60 ? text[..60].TrimEnd('-') : text;
        return (text.Length == 0 ? "project" : text) + ".flowchemy.json";
    }

    // With ?check=true nothing is downloaded: the editor asks first, so it can show a refusal where the user works
    // (R4.13) and only then lets the browser fetch the file. A refusal is audited either way; the export itself is
    // audited when the file is sent.
    private static async Task<Results<NotFound, ProblemHttpResult, NoContent, FileContentHttpResult>> ExportAsync(
        Guid id, bool? check, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await db.Projects.AsNoTracking().Include(row => row.Workflows).FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is not { } project)
        {
            return TypedResults.NotFound();
        }

        if (DocumentOf(project, timeProvider) is not { } document)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored workflow can't be read.",
                detail: "A workflow of this project was changed outside NeuRail and has errors, so the project can't be exported.");
        }

        // A key typed into a property would leave in the file as plain text (DEC-109): the export is refused and says
        // which widget and property, never the value. Check warns about the same properties with the same code.
        var actor = ApiEndpoints.Actor(context);
        var secrets = SecretsIn(document);
        if (secrets.Count > 0)
        {
            await audit.WriteAsync(new AuditEntry(AuditEventTypes.ProjectExportRefused, actor.UserId, db.CurrentWorkspaceId, project.Name) { Details = new Dictionary<string, object?> { ["project"] = project.Id } }, cancellationToken);
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The project wasn't exported: a property holds what looks like a secret.",
                detail: $"{string.Join(" ", secrets.Take(MaxSecretsListed).Select(issue => issue.Message))}{(secrets.Count > MaxSecretsListed ? $" And {secrets.Count - MaxSecretsListed} more." : string.Empty)} {SecretProperties.Recommendation}",
                extensions: new Dictionary<string, object?> { ["code"] = IssueCodes.SecretInProperty, ["issues"] = secrets.Take(MaxSecretsListed).ToList() });
        }

        if (check == true)
        {
            return TypedResults.NoContent();
        }

        await audit.WriteAsync(new AuditEntry(AuditEventTypes.ProjectExported, actor.UserId, db.CurrentWorkspaceId, project.Name) { Details = new Dictionary<string, object?> { ["project"] = project.Id } }, cancellationToken);
        return TypedResults.File(Encoding.UTF8.GetBytes(ProjectSerializer.Write(document)), "application/json", FileName(project.Name));
    }

    /// <summary>The most refused properties an export's answer lists.</summary>
    internal const int MaxSecretsListed = 10;

    /// <summary>The property values and project variables of a project file that look like secrets (DEC-109), a property named after its workflow when the project has several.</summary>
    /// <param name="document">The project file.</param>
    /// <returns>The issues, as errors, at <c>workflows[i].widgets[j].properties.name</c>.</returns>
    internal static List<ValidationIssue> SecretsIn(ProjectDocument document) =>
    [
        .. document.Workflows.SelectMany((workflow, index) => SecretProperties.Find(workflow, IssueSeverity.Error).Select(issue => issue with
        {
            Message = document.Workflows.Count > 1 ? $"{workflow.Name}: {issue.Message}" : issue.Message,
            Path = $"workflows[{index}].{issue.Path}",
        })),

        // They are checked when they are saved; this finds one stored before NeuRail knew what its value looks like.
        .. (document.Configuration?.Variables ?? []).Where(variable => variable.HoldsSecret()).Select(variable =>
            new ValidationIssue(IssueCodes.SecretInProperty, IssueSeverity.Error, $"The project's variable {variable.Name} holds what looks like a secret.", SecretProperties.Recommendation) { Path = "configuration.variables" }),
    ];

    /// <summary>
    /// A stored project as a project file (<c>docs/WORKFLOW_FORMAT.md</c>): its workflows, <c>main</c> first, with its
    /// name, description, category and Configuration. Export and Save as template share it.
    /// </summary>
    /// <param name="project">The project, with its workflows loaded.</param>
    /// <param name="timeProvider">The clock, for <c>exportedAt</c>.</param>
    /// <returns>The document, or <see langword="null"/> when a workflow was changed outside NeuRail and can't be read.</returns>
    public static ProjectDocument? DocumentOf(Project project, TimeProvider timeProvider)
    {
        var workflows = new List<WorkflowDocument>();
        foreach (var row in project.Workflows.OrderBy(row => row.WorkflowId == WorkflowDocument.MainId ? 0 : 1).ThenBy(row => row.WorkflowId, StringComparer.Ordinal))
        {
            if (WorkflowSerializer.Read(row.Document).Workflow is not { } workflow)
            {
                return null;
            }

            workflows.Add(workflow);
        }

        return new ProjectDocument
        {
            Schema = ProjectDocument.SchemaUrl,
            Name = project.Name,
            Description = project.Description,
            Category = project.Category,
            Configuration = ProjectConfigurations.Read(project.Configuration),
            ExportedAt = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            ExportedBy = ExportedBy,
            Workflows = workflows,
        };
    }

    private static async Task<Results<ValidationProblem, Ok<ImportResultDto>>> ImportAsync(
        ImportDto input,
        HttpContext context,
        NeuRailDbContext db,
        IWidgetCatalog catalog,
        WorkflowValidator validator,
        NeuRailLimits limits,
        AuditLog audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Text))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["text"] = ["Choose a project file."] }, title: "The import has problems.");
        }

        return TypedResults.Ok(await ImportTextAsync(input.Text, input.ImportAnyway, false, null, context, db, catalog, validator, limits, audit, timeProvider, cancellationToken));
    }

    /// <summary>
    /// Imports a project file as a new project, the way Import does: checked, with each issue at its line and column.
    /// The Marketplace's Use (R1.42) shares it, so a template is checked like any imported file.
    /// </summary>
    /// <param name="text">The project file.</param>
    /// <param name="importAnyway">
    /// Whether the issues of the workflows' widgets still let it in: warnings, such as missing references, for Import
    /// anyway; and errors too for a template, whose files were taken out, so its settings are filled in on the canvas
    /// the way an unfinished saved workflow is. A file that can't be read, or a workspace at its cap, never gets in.
    /// </param>
    /// <param name="template">Whether the file is a template, whose widget errors are left for the canvas.</param>
    /// <param name="name">The new project's name, or <see langword="null"/> for the file's own.</param>
    /// <param name="context">The request, for the audit entry.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="validator">The workflow validator.</param>
    /// <param name="limits">The configured limits.</param>
    /// <param name="audit">The audit log.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new project, or none, with every issue found.</returns>
    public static async Task<ImportResultDto> ImportTextAsync(
        string text,
        bool importAnyway,
        bool template,
        string? name,
        HttpContext context,
        NeuRailDbContext db,
        IWidgetCatalog catalog,
        WorkflowValidator validator,
        NeuRailLimits limits,
        AuditLog audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var options = context.RequestServices.GetRequiredService<WorkflowReading>().Options(limits.ImportBytes);
        var read = ProjectSerializer.Read(text, options);
        var issues = read.Issues.ToList();
        var widgetIssues = new List<ValidationIssue>();
        var databases = context.RequestServices.GetRequiredService<DatabaseCredentialKind>();
        if (read.Project is { } project)
        {
            if (project.Description?.Length > Project.MaxDescriptionLength)
            {
                issues.Add(ValidationIssue.Error(
                        IssueCodes.InvalidFieldValue, $"\"description\" is longer than {Project.MaxDescriptionLength} characters.", "Shorten it.")
                    .AtPath("description"));
            }

            for (var i = 0; i < project.Workflows.Count; i++)
            {
                var prefix = $"workflows[{i}].";
                var validated = validator.Validate(project.Workflows[i]).Select(issue => issue.AtPath(prefix + issue.Path)).ToList();
                widgetIssues.AddRange(validated);
                issues.AddRange(validated);
                issues.AddRange(await WorkflowReferences.CheckAsync(project.Workflows[i], catalog, db, databases, IssueSeverity.Warning, prefix, cancellationToken, project.Configuration));
            }

            if (await db.Projects.CountAsync(cancellationToken) >= ProjectEndpoints.MaxPerWorkspace)
            {
                issues.Add(ValidationIssue.Error(
                    IssueCodes.InvalidFieldValue,
                    $"A workspace may have at most {ProjectEndpoints.MaxPerWorkspace} projects.",
                    "Delete some projects first."));
            }
        }

        var blocking = issues.Exists(issue => issue.Severity == IssueSeverity.Error && !(template && widgetIssues.Contains(issue)));
        options.CapIssues(issues);
        var positions = JsonPositions.Index(text);
        issues = [.. issues.Select(issue => issue.Line is null && positions.Find(issue.Path) is { } position
            ? issue with { Line = position.Line, Column = position.Column }
            : issue)];
        if (read.Project is null
            || blocking
            || (!importAnyway && issues.Exists(issue => issue.Severity == IssueSeverity.Warning)))
        {
            return new ImportResultDto(null, issues);
        }

        var created = await AddProjectAsync(
            context, db, audit, template ? "template" : "import", name ?? read.Project.Name, read.Project.Description, read.Project.Category, read.Project.Workflows, timeProvider, cancellationToken, read.Project.Configuration);
        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.ProjectImported, actor.UserId, db.CurrentWorkspaceId, created.Name), cancellationToken);
        return new ImportResultDto(await ProjectEndpoints.ToDtoAsync(created, created.Workflows, catalog, db, cancellationToken), issues);
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Created<ProjectDto>>> DuplicateAsync(
        Guid id, HttpContext context, NeuRailDbContext db, IWidgetCatalog catalog, WorkspaceFileStore files, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var source = await db.Projects.AsNoTracking().Include(row => row.Workflows).Include(row => row.Files)
            .FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (source is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        await ApiEndpoints.CheckCapAsync(db.Projects, ProjectEndpoints.MaxPerWorkspace, "projects", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: "The project can't be duplicated.");
        }

        const string Suffix = " (copy)";
        var name = source.Name.Length + Suffix.Length > Project.MaxNameLength
            ? source.Name[..(Project.MaxNameLength - Suffix.Length)].TrimEnd() + Suffix
            : source.Name + Suffix;
        // A stored workflow that no longer reads (changed outside NeuRail, or over today's limits) stops the copy, as it
        // stops an export: dropping it would make a copy that silently misses a workflow.
        var workflows = source.Workflows.Select(row => WorkflowSerializer.Read(row.Document).Workflow).ToList();
        if (workflows.Any(workflow => workflow is null))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The stored workflow can't be read.",
                detail: "A workflow of this project was changed outside NeuRail or is over the limits, so the project can't be duplicated.");
        }

        var copy = await AddProjectAsync(context, db, audit, "duplicate", name, source.Description, source.Category, workflows.OfType<WorkflowDocument>(), timeProvider, cancellationToken, ProjectConfigurations.Read(source.Configuration));

        // Files get new ids and their own content, so deleting either project leaves the other's files alone.
        var newIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in source.Files.OrderBy(file => file.CreatedAt))
        {
            Stream content;
            try
            {
                content = files.OpenRead(file);
            }
            catch (IOException)
            {
                // Content lost from the data folder: the copy's Data Source reports the missing file, as the original's would.
                continue;
            }

            await using (content)
            {
                var added = await files.AddAsync(copy.Id, file.FileName, content, cancellationToken);
                newIds[file.Id.ToString()] = added.Id.ToString();
            }
        }

        if (newIds.Count > 0)
        {
            foreach (var row in copy.Workflows)
            {
                var workflow = WorkflowSerializer.Read(row.Document).Workflow!;
                WorkflowRows.Replace(row, WorkflowSerializer.Write(WorkflowReferences.ReplaceFiles(workflow, catalog, newIds)));
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.Created($"/api/v1/projects/{copy.Id}", await ProjectEndpoints.ToDtoAsync(copy, copy.Workflows, catalog, db, cancellationToken));
    }

    /// <summary>
    /// Adds a project with the given workflows, each stored in its canonical form, created by the request's user, with
    /// its <c>project.created</c> event (R4.9, R4.10) saved in the same write.
    /// </summary>
    private static async Task<Project> AddProjectAsync(
        HttpContext context,
        NeuRailDbContext db,
        AuditLog audit,
        string via,
        string name,
        string? description,
        string? category,
        IEnumerable<WorkflowDocument> workflows,
        TimeProvider timeProvider,
        CancellationToken cancellationToken,
        ProjectConfiguration? configuration = null)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = ApiEndpoints.Actor(context).UserId;
        var project = new Project
        {
            Id = Guid.NewGuid(),
            CreatedBy = userId,
            UpdatedBy = userId,
            Name = name.Trim(),
            Description = ApiEndpoints.Optional(description),
            Category = ApiEndpoints.Optional(category),
            Configuration = ProjectConfigurations.Write(configuration),
            CreatedAt = now,
            UpdatedAt = now,
        };
        foreach (var workflow in workflows)
        {
            project.Workflows.Add(WorkflowRows.New(project.Id, workflow.Id, WorkflowSerializer.Write(workflow), now, userId));
        }

        db.Projects.Add(project);
        await audit.WriteAsync(ApiEndpoints.Lifecycle(AuditEventTypes.ProjectCreated, context, db, project.Id.ToString(), new() { ["via"] = via }), cancellationToken);
        return project;
    }
}
