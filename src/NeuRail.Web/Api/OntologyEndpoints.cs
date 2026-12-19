using System.Text;
using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The workspace's ontologies: <c>/api/v1/ontologies</c> (DEC-069, plan §5). Every query is scoped to the caller's
/// workspace; documents are capped at <see cref="OntologyLimits.MaxBytes"/> and must read, and a document holding
/// something that looks like a secret is refused (FCH7109). Saves name the version they opened (409 otherwise); a delete
/// is refused while workflows use the ontology, and lists them. Create, save, import, delete, reset, refresh and a
/// lowered sensitivity are audited.
/// </summary>
internal static class OntologyEndpoints
{
    /// <summary>The most ontologies a workspace may have.</summary>
    public const int MaxPerWorkspace = 200;

    // A document of MaxBytes escaped in JSON can take several times its size.
    private const long RequestLimit = 4L * OntologyLimits.MaxBytes;

    private const string ProblemTitle = "The ontology has problems.";

    /// <summary>Maps the ontology endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapOntologyEndpoints(this RouteGroupBuilder api)
    {
        var ontologies = api.MapGroup("/ontologies").WithMetadata(new RequestSizeLimitAttribute(RequestLimit));
        ontologies.MapGet(string.Empty, ListAsync);
        ontologies.MapPost(string.Empty, CreateAsync);
        ontologies.MapPost("/import", ImportAsync).RequireRateLimiting(RateLimits.Import);
        ontologies.MapPost("/check", CheckAsync);
        ontologies.MapGet("/{id:guid}", GetAsync);
        ontologies.MapPut("/{id:guid}", UpdateAsync);
        ontologies.MapDelete("/{id:guid}", DeleteAsync);
        ontologies.MapGet("/{id:guid}/usage", UsageAsync);
        ontologies.MapGet("/{id:guid}/export", ExportAsync);
        ontologies.MapGet("/{id:guid}/check-report", CheckReportAsync);
        ontologies.MapPost("/{id:guid}/refresh-suggestions", RefreshAsync).RequireRateLimiting(RateLimits.CredentialTest);
        ontologies.MapOntologyHelperEndpoints();
    }

    private sealed record Listed(Guid Id, string Name, string? Description, DateTime UpdatedAt, string? UpdatedBy, bool HasSuggested);

    private static async Task<Results<ValidationProblem, Ok<OntologyPageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "ontologies") is { } problem)
        {
            return problem;
        }

        // Names first, documents only for the page served.
        var (items, total, served, size) = await ListPaging.PageAsync(
            db.Ontologies.Select(row => new Listed(row.Id, row.Name, row.Description, row.UpdatedAt, row.UpdatedBy, row.Suggested != null)),
            search,
            row => [row.Name, row.Description],
            rows => rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Id),
            page,
            pageSize,
            cancellationToken);
        var ids = items.Select(item => item.Id).ToList();
        var documents = await db.Ontologies.AsNoTracking().Where(row => ids.Contains(row.Id)).Select(row => new { row.Id, row.Document, row.Format }).ToDictionaryAsync(row => row.Id, cancellationToken);
        return TypedResults.Ok(new OntologyPageDto(
            [.. items.Select(item =>
            {
                // The same checks the editor runs, so the canvas's health dots agree with it.
                var read = OntologyValidator.Default.Check(documents[item.Id].Document, documents[item.Id].Format);
                var document = read.Document;
                var things = document?.Classes.Count ?? 0;
                var drafts = document?.Classes.Values.Count(thing => !thing.IsConfirmed) ?? 0;
                var errors = document is null ? Math.Max(1, read.Issues.Count(issue => issue.Severity == IssueSeverity.Error)) : read.Issues.Count(issue => issue.Severity == IssueSeverity.Error);
                return new OntologySummaryDto(
                    item.Id, item.Name, item.Description, things, drafts, item.HasSuggested, ApiEndpoints.Utc(item.UpdatedAt), item.UpdatedBy,
                    errors, read.Issues.Count(issue => issue.Severity == IssueSeverity.Warning));
            })],
            total,
            served,
            size));
    }

    private static async Task<Results<NotFound, Ok<OntologyDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken) =>
        await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is { } row
            ? TypedResults.Ok(ToDto(row))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<OntologyDto>>> CreateAsync(
        OntologyInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await ValidateAsync(input, null, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new OntologyRecord
        {
            Id = Guid.NewGuid(),
            Name = input.Name,
            Description = ApiEndpoints.Optional(input.Description),
            Format = input.Format,
            Document = string.IsNullOrWhiteSpace(input.Document) ? OntologySerializer.Write(new OntologyDocument { Name = input.Name }, input.Format) : input.Document,
            CreatedAt = now,
            UpdatedAt = now,
            UpdatedBy = UserName(context),
            Version = 1,
        };
        db.Ontologies.Add(row);
        var actor = ApiEndpoints.Actor(context);
        if (await UniqueNames.SaveAsync(
                () => audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologyCreated, actor.UserId, db.CurrentWorkspaceId, row.Name, actor.IpAddress), cancellationToken),
                NameInUse(input.Name),
                ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/ontologies/{row.Id}", ToDto(row));
    }

    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Ok<OntologyDto>>> UpdateAsync(
        Guid id, OntologyInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        if (input.Version is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["version"] = ["Send the version you opened."] }, title: ProblemTitle);
        }

        if (await ValidateAsync(input, id, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (row.Version != input.Version)
        {
            return Conflict();
        }

        var before = OntologySerializer.Read(row.Document, row.Format).Document;
        var after = OntologySerializer.Read(input.Document, input.Format).Document!;
        var lowered = before is null ? [] : Lowered(before, after);
        if (lowered.Any(change => change.Why is null) && ApiEndpoints.Optional(input.Reason) is null)
        {
            // Lowering a label needs a reason (spec §5.5b): the request's, or the override's in the document.
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["reason"] = [$"Say why {string.Join(", ", lowered.Where(change => change.Why is null).Select(change => change.Change))} may be shown: lower it on the Data Map's 🔒, or add neurail.sensitivity_override with a reason."] },
                title: ProblemTitle);
        }

        var oldName = row.Name;
        row.Name = input.Name;
        row.Description = ApiEndpoints.Optional(input.Description);
        row.Format = input.Format;
        row.Document = input.Document;
        row.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        row.UpdatedBy = UserName(context);
        row.Version++;
        var actor = ApiEndpoints.Actor(context);
        var reason = ApiEndpoints.Optional(input.Reason);
        var type = ApiEndpoints.Optional(input.Reset) is null ? AuditEventTypes.OntologyUpdated : AuditEventTypes.OntologyReset;
        var subject = type == AuditEventTypes.OntologyReset ? $"{row.Name}: {input.Reset!.Trim()}" : oldName == row.Name ? row.Name : $"{oldName} → {row.Name}";
        try
        {
            if (await UniqueNames.SaveAsync(
                    () => audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject, actor.IpAddress), cancellationToken),
                    NameInUse(input.Name),
                    ProblemTitle) is { } lost)
            {
                return lost;
            }

            // Saved: now the lowered labels, each its own entry (who, when, from, to and why).
            foreach (var (change, why) in lowered)
            {
                var because = reason ?? why;
                await audit.WriteAsync(
                    new AuditEntry(AuditEventTypes.OntologySensitivityLowered, actor.UserId, db.CurrentWorkspaceId, $"{row.Name}: {change}{(because is null ? string.Empty : $" ({because})")}", actor.IpAddress),
                    CancellationToken.None);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another save took the same version between the read and this write.
            return Conflict();
        }

        return TypedResults.Ok(ToDto(row));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var workflows = await WorkflowsUsingAsync(db, row.Name, cancellationToken);
        if (workflows.Count > 0)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The ontology is in use.",
                detail: $"{string.Join(", ", workflows)} {(workflows.Count == 1 ? "uses" : "use")} {ReferenceSyntax.Ontology.Reference(row.Name)}. Change {(workflows.Count == 1 ? "it" : "them")} first.",
                extensions: new Dictionary<string, object?> { ["workflows"] = workflows });
        }

        db.Ontologies.Remove(row);
        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologyDeleted, actor.UserId, db.CurrentWorkspaceId, row.Name, actor.IpAddress), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NotFound, Ok<OntologyUsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var name = await db.Ontologies.AsNoTracking().Where(row => row.Id == id).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken);
        return name is null ? TypedResults.NotFound() : TypedResults.Ok(new OntologyUsageDto(await WorkflowsUsingAsync(db, name, cancellationToken)));
    }

    // The saved ontology's check as SARIF 2.1.0 or JSON (spec §5.5b): names, messages and positions, never data values.
    private static async Task<Results<NotFound, ValidationProblem, FileContentHttpResult>> CheckReportAsync(
        Guid id, string? format, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var sarif = string.IsNullOrEmpty(format) || string.Equals(format, "sarif", StringComparison.OrdinalIgnoreCase);
        if (!sarif && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Export the check as sarif or json."] }, title: ProblemTitle);
        }

        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var suggested = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        var context = await ContextAsync(db, OntologySerializer.Read(row.Document, row.Format).Document, suggested, cancellationToken);
        var result = OntologyValidator.Default.Check(row.Document, row.Format, context);
        var file = FileName(row.Name) + (row.Format == OntologyFormat.Json ? ".ontology.json" : ".ontology.yaml");
        List<(ValidationIssue Issue, OntologySpan? Span)> issues = [.. result.Issues.Select(issue => (issue, result.Positions.Find(issue.Path)))];
        return sarif
            ? TypedResults.File(Encoding.UTF8.GetBytes(OntologyCheckReport.Sarif(file, issues)), "application/sarif+json", FileName(row.Name) + ".check.sarif")
            : TypedResults.File(Encoding.UTF8.GetBytes(OntologyCheckReport.Json(file, issues)), "application/json", FileName(row.Name) + ".check.json");
    }

    private static async Task<Results<NotFound, ValidationProblem, FileContentHttpResult>> ExportAsync(
        Guid id, string? format, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.AsNoTracking().FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        OntologyFormat target;
        if (string.IsNullOrEmpty(format))
        {
            target = row.Format;
        }
        else if (!Enum.TryParse(format, ignoreCase: true, out target) || !Enum.IsDefined(target))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Export as yaml or json."] }, title: ProblemTitle);
        }

        // The same format exports the text as saved; the other is written from the document, which keeps every value.
        var text = target == row.Format ? row.Document : OntologySerializer.Read(row.Document, row.Format).Document is { } document ? OntologySerializer.Write(document, target) : null;
        if (text is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["The ontology doesn't read, so it can only be exported as it was saved."] }, title: ProblemTitle);
        }

        var extension = target == OntologyFormat.Json ? ".ontology.json" : ".ontology.yaml";
        var type = target == OntologyFormat.Json ? "application/json" : "application/yaml";
        return TypedResults.File(Encoding.UTF8.GetBytes(text), type, FileName(row.Name) + extension);
    }

    private static async Task<Results<ValidationProblem, Created<OntologyDto>>> ImportAsync(
        OntologyImportDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var extension = Path.GetExtension(input.FileName ?? string.Empty).ToLowerInvariant();
        OntologyFormat? format = extension switch
        {
            ".yaml" or ".yml" => OntologyFormat.Yaml,
            ".json" => OntologyFormat.Json,
            _ => null,
        };
        if (format is null)
        {
            errors["fileName"] = ["Import a .yaml, .yml or .json file."];
        }

        if (input.Content is null || Encoding.UTF8.GetByteCount(input.Content) > OntologyLimits.MaxBytes)
        {
            errors["content"] = [$"Import a file of at most {OntologyLimits.MaxBytes / 1024} KB."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var read = OntologySerializer.Read(input.Content!, format!.Value);
        if (read.Document is null)
        {
            return DocumentProblem("content", read.Issues);
        }

        var stem = Path.GetFileNameWithoutExtension(input.FileName!);
        stem = stem.EndsWith(".ontology", StringComparison.OrdinalIgnoreCase) ? stem[..^".ontology".Length] : stem;
        var name = ApiEndpoints.Optional(input.Name) ?? (ReferenceNames.IsValid(read.Document.Name ?? string.Empty) ? read.Document.Name! : stem);
        var text = OntologySerializer.Write(read.Document, format.Value);
        var create = new OntologyInputDto(name, read.Document.Description is { Length: <= OntologyRecord.MaxDescriptionLength } description ? description : null, format.Value, text);
        if (await ValidateAsync(create, null, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new OntologyRecord
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = create.Description,
            Format = format.Value,
            Document = text,
            CreatedAt = now,
            UpdatedAt = now,
            UpdatedBy = UserName(context),
            Version = 1,
        };
        db.Ontologies.Add(row);
        var actor = ApiEndpoints.Actor(context);
        if (await UniqueNames.SaveAsync(
                () => audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologyImported, actor.UserId, db.CurrentWorkspaceId, row.Name, actor.IpAddress), cancellationToken),
                NameInUse(name),
                ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/ontologies/{row.Id}", ToDto(row));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyCheckResultDto>>> CheckAsync(
        OntologyCheckDto input, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(input.Format))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Choose yaml or json."] }, title: ProblemTitle);
        }

        OntologyDocument? suggested = null;
        if (input.Id is { } id)
        {
            var row = await db.Ontologies.AsNoTracking().Where(each => each.Id == id).Select(each => new { each.Suggested }).FirstOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                return TypedResults.NotFound();
            }

            suggested = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        }

        var text = input.Document ?? string.Empty;
        var read = OntologySerializer.Read(text, input.Format);
        var context = await ContextAsync(db, read.Document, suggested, cancellationToken);
        var result = OntologyValidator.Default.Check(text, input.Format, context);
        return TypedResults.Ok(new OntologyCheckResultDto([.. result.Issues.Select(issue => new OntologyIssueDto(issue, result.Positions.Find(issue.Path)))]));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<OntologyDto>>> RefreshAsync(
        Guid id, OntologyRefreshDto input, HttpContext context, NeuRailDbContext db, OntologySuggestions suggestions, OntologyHelpers helpers, AuditLog audit,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var row = await db.Ontologies.FirstOrDefaultAsync(each => each.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var sources = input.Sources ?? [];
        if (sources.Count is 0 or > OntologySuggestions.MaxSources
            || sources.Any(source => string.IsNullOrWhiteSpace(source.Name) || source.Name.Length > 200 || source.Path?.Length > 1024))
        {
            return Problem("sources", $"Choose 1 to {OntologySuggestions.MaxSources} sources: a database credential, a CSV or Excel file in a store, or a store's documents.");
        }

        if (input.Assistant?.Length > 200)
        {
            return Problem("assistant", "Choose an assistant from the list.");
        }

        var baseline = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        OntologyDocument draft;
        try
        {
            // A model helps only with documents, and only when one was chosen.
            var helper = string.IsNullOrWhiteSpace(input.Assistant) || sources.All(source => KindOf(source) != OntologySourceKind.Documents)
                ? null
                : await helpers.ResolveAsync(input.Assistant.Trim(), cancellationToken);
            draft = await suggestions.RefreshAsync(
                row.Name,
                baseline,
                [.. sources.Select(source => new OntologySource(KindOf(source), source.Name.Trim(), source.Path?.Trim()))],
                cancellationToken,
                helper);
        }
        catch (WidgetException exception)
        {
            return Problem("sources", $"{exception.Message} {exception.Recommendation}".Trim());
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        row.Suggested = OntologySerializer.Write(draft, OntologyFormat.Yaml);
        row.SuggestedAt = now;

        // A new, empty ontology starts from the suggestion: every thing a draft card until the user confirms it.
        if (OntologySerializer.Read(row.Document, row.Format).Document is not { Classes.Count: > 0 })
        {
            row.Document = OntologySerializer.Write(draft with { Name = row.Name }, row.Format);
            row.Version++;
            row.UpdatedAt = now;
            row.UpdatedBy = UserName(context);
        }

        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologySuggestionsRefreshed, actor.UserId, db.CurrentWorkspaceId, row.Name, actor.IpAddress), cancellationToken);
        return TypedResults.Ok(ToDto(row));
    }

    // A store's CSV or Excel file is a table; anything else in a store is documents; a credential is a database.
    private static OntologySourceKind KindOf(OntologySourceDto source) =>
        !ReferenceSyntax.Store.HasReferences(source.Name) ? OntologySourceKind.Database
        : source.Path is { } path && TableFiles.Contains(System.IO.Path.GetExtension(path.Trim()), StringComparer.OrdinalIgnoreCase) ? OntologySourceKind.File
        : OntologySourceKind.Documents;

    private static readonly string[] TableFiles = [".csv", ".tsv", ".xlsx"];

    /// <summary>The workflows that refer to an ontology, as "Project · Workflow", in name order.</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="name">The ontology's name.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The workflows.</returns>
    internal static async Task<IReadOnlyList<string>> WorkflowsUsingAsync(NeuRailDbContext db, string name, CancellationToken cancellationToken)
    {
        var workflows = (await db.Workflows.AsNoTracking().Select(workflow => new { workflow.ProjectId, workflow.WorkflowId, workflow.Document }).ToListAsync(cancellationToken))
            .Where(workflow => ReferenceUsage.RefersTo(workflow.Document, ReferenceSyntax.Ontology, name))
            .ToList();
        if (workflows.Count == 0)
        {
            return [];
        }

        var projectIds = workflows.Select(workflow => workflow.ProjectId).ToHashSet();
        var projects = await db.Projects.AsNoTracking().Where(project => projectIds.Contains(project.Id)).ToDictionaryAsync(project => project.Id, project => project.Name, cancellationToken);
        return [.. workflows
            .Select(workflow => $"{projects.GetValueOrDefault(workflow.ProjectId, "?")} · {WorkflowName(workflow.Document) ?? workflow.WorkflowId}")
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static string? WorkflowName(string document)
    {
        try
        {
            using var json = JsonDocument.Parse(document);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // What the server knows and the browser doesn't: the workspace's sources and the ontologies a document imports.
    private static async Task<OntologyValidationContext> ContextAsync(NeuRailDbContext db, OntologyDocument? document, OntologyDocument? suggested, CancellationToken cancellationToken)
    {
        var credentials = await db.Credentials.AsNoTracking().Where(row => row.Kind == DatabaseCredentialKind.KindId).Select(row => row.Name).ToListAsync(cancellationToken);
        var stores = await db.DocumentStores.AsNoTracking().Select(row => row.Name).ToListAsync(cancellationToken);
        var sources = new HashSet<string>(credentials.Concat(stores.Select(ReferenceSyntax.Store.Reference)), StringComparer.OrdinalIgnoreCase);

        // The imports, followed to the depth the validator allows.
        var imported = new Dictionary<string, OntologyDocument>(StringComparer.OrdinalIgnoreCase);
        var wanted = document?.Imports.Where(name => ReferenceNames.IsValid(name)).ToList() ?? [];
        for (var depth = 0; depth < OntologyLimits.MaxImportDepth && wanted.Count > 0; depth++)
        {
            var rows = await db.Ontologies.AsNoTracking().Where(row => wanted.Contains(row.Name)).Select(row => new { row.Name, row.Document, row.Format }).ToListAsync(cancellationToken);
            wanted = [];
            foreach (var row in rows.Where(row => !imported.ContainsKey(row.Name)))
            {
                if (OntologySerializer.Read(row.Document, row.Format).Document is { } found)
                {
                    imported[row.Name] = found;
                    wanted.AddRange(found.Imports.Where(name => ReferenceNames.IsValid(name) && !imported.ContainsKey(name)));
                }
            }
        }

        return new OntologyValidationContext
        {
            Sources = sources,
            Suggested = suggested,
            ResolveImport = name => imported.GetValueOrDefault(name),
        };
    }

    // Every column whose effective sensitivity went down (its detail's label, else what its name suggests), as
    // "Thing.detail confidential → internal", with the override's reason when the document gives one. Columns are matched
    // by source, table and column, so renaming a detail or its thing doesn't hide a lowering.
    private static List<(string Change, string? Why)> Lowered(OntologyDocument before, OntologyDocument after)
    {
        // A detail is compared with what read the same column before, and with the detail of the same name, whichever was
        // stricter: changing the table, the column or the name in the same save can't hide a lowering.
        var old = EffectiveLabels(before);
        var byName = old.Values.GroupBy(each => each.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Max(each => each.Label), StringComparer.Ordinal);
        var lowered = new List<(string Change, string? Why)>();
        foreach (var (key, now) in EffectiveLabels(after))
        {
            Sensitivity? was = old.TryGetValue(key, out var same) ? same.Label : null;
            if (byName.TryGetValue(now.Name, out var named) && (was is null || named > was))
            {
                was = named;
            }

            if (was is { } earlier && now.Label < earlier)
            {
                lowered.Add(($"{now.Name} {Lower(earlier)} → {Lower(now.Label)}", now.Why));
            }
        }

        return lowered;
    }

    // Each detail's effective label by (source, table, column); a thing without a source or table is keyed by its name.
    private static Dictionary<(string Source, string Table, string Column), (Sensitivity Label, string Name, string? Why)> EffectiveLabels(OntologyDocument document)
    {
        var labels = new Dictionary<(string Source, string Table, string Column), (Sensitivity Label, string Name, string? Why)>();
        foreach (var (thing, definition) in document.Classes)
        {
            var source = (definition.Annotation(OntologyAnnotations.Source) ?? string.Empty).ToUpperInvariant();
            // The table's own name, without a schema or quotes, as reads match it.
            var table = (definition.Annotation(OntologyAnnotations.Table) is { Length: > 0 } named ? named.Split('.')[^1].Trim().Trim('[', ']', '"', '`') : thing).ToUpperInvariant();
            foreach (var detail in document.SlotNamesOf(thing))
            {
                if (document.SlotOf(thing, detail) is not { } slot || document.IsLink(slot))
                {
                    continue;
                }

                var key = (source, table, (slot.Annotation(OntologyAnnotations.Column) ?? detail).ToUpperInvariant());
                var label = OntologySensitivity.Of(detail, slot);
                var why = slot.Annotations.Find(OntologyAnnotations.SensitivityOverride)?.Entries.Find("reason")?.Text?.Trim();
                // Two details reading one column: the stricter one counts, so neither can lower it alone.
                if (!labels.TryGetValue(key, out var known) || label > known.Label)
                {
                    labels[key] = (label, $"{thing}.{detail}", string.IsNullOrEmpty(why) ? null : why);
                }
            }
        }

        return labels;
    }

    private static string Lower(Sensitivity label) => label.ToString().ToLowerInvariant();

    private static async Task<ValidationProblem?> ValidateAsync(OntologyInputDto input, Guid? id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name ?? string.Empty))
        {
            errors["name"] = [ReferenceNames.Rule];
        }
        else if (await db.Ontologies.AnyAsync(row => row.Name == input.Name && row.Id != id, cancellationToken))
        {
            // The column compares without case, so this finds Sales for sales too.
            errors["name"] = [NameInUse(input.Name!)];
        }

        if (id is null)
        {
            await ApiEndpoints.CheckCapAsync(db.Ontologies, MaxPerWorkspace, "ontologies", errors, cancellationToken);
        }

        if (input.Description?.Length > OntologyRecord.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {OntologyRecord.MaxDescriptionLength} characters."];
        }

        if (input.Reason?.Length > 200 || input.Reset?.Length > 200)
        {
            errors[input.Reason?.Length > 200 ? "reason" : "reset"] = ["Keep it to 200 characters."];
        }

        if (!Enum.IsDefined(input.Format))
        {
            errors["format"] = ["Choose yaml or json."];
        }
        else if (input.Document is null || Encoding.UTF8.GetByteCount(input.Document) > OntologyLimits.MaxBytes)
        {
            errors["document"] = [$"Keep the document to {OntologyLimits.MaxBytes / 1024} KB."];
        }
        else if (!string.IsNullOrWhiteSpace(input.Document))
        {
            // The document must read, and nothing that looks like a secret is ever stored.
            var read = OntologySerializer.Read(input.Document, input.Format);
            var issues = read.Document is null ? read.Issues : OntologyValidator.Default.Validate(read.Document, OntologyValidationContext.Empty);
            var refused = read.Document is null
                ? issues.Where(issue => issue.Severity == IssueSeverity.Error).ToList()
                : [.. issues.Where(issue => issue.Code == IssueCodes.OntologySecret || (issue.Code == IssueCodes.OntologyTooLarge && issue.Severity == IssueSeverity.Error))];
            if (refused.Count > 0)
            {
                errors["document"] = [.. refused.Take(20).Select(Describe)];
            }
        }

        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors, title: ProblemTitle);
    }

    private static string Describe(ValidationIssue issue) => $"{issue.Code}: {issue.Message} {issue.Recommendation}".Trim();

    private static ValidationProblem DocumentProblem(string field, IEnumerable<ValidationIssue> issues) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [.. issues.Where(issue => issue.Severity == IssueSeverity.Error).Take(20).Select(Describe)] },
            title: ProblemTitle);

    private static ValidationProblem Problem(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, title: ProblemTitle);

    private static ProblemHttpResult Conflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The ontology changed elsewhere.",
        detail: "Someone saved this ontology after you opened it. Reload to see the latest version; your unsaved changes here would be lost.");

    private static string NameInUse(string name) => $"An ontology named \"{name}\" already exists.";

    private static string? UserName(HttpContext context) =>
        context.User.Identity?.Name is { Length: > 0 } name ? name[..Math.Min(name.Length, OntologyRecord.MaxUpdatedByLength)] : null;

    private static string FileName(string name)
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

        return slug.Length == 0 ? "ontology" : slug.ToString().TrimEnd('-');
    }

    private static OntologyDto ToDto(OntologyRecord row) => new(
        row.Id,
        row.Name,
        row.Description,
        row.Format,
        row.Document,
        row.Suggested,
        row.SuggestedAt is { } at ? ApiEndpoints.Utc(at) : null,
        ApiEndpoints.Utc(row.CreatedAt),
        ApiEndpoints.Utc(row.UpdatedAt),
        row.UpdatedBy,
        row.Version);
}
