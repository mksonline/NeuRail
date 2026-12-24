using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Ontologies;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;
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
/// lowered sensitivity (in a save, or an override a created or imported document brings) are audited. The other parts:
/// <c>OntologyEndpoints.Transfer.cs</c> and <c>OntologyEndpoints.Checks.cs</c>; labels are compared in <see cref="OntologyLabels"/>.
/// </summary>
internal static partial class OntologyEndpoints
{
    /// <summary>The most ontologies a workspace may have.</summary>
    public const int MaxPerWorkspace = 200;

    // A document of MaxBytes escaped in JSON can take several times its size.
    private const long RequestLimit = 4L * OntologyLimits.MaxBytes;

    // The picture travels as text in JSON, where each of its quotes takes six characters.
    private const long LayoutRequestLimit = 4L * OntologyLayout.MaxBytes;

    private const string ProblemTitle = "The ontology has problems.";

    /// <summary>Maps the ontology endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapOntologyEndpoints(this RouteGroupBuilder api)
    {
        var ontologies = api.MapGroup("/ontologies").WithMetadata(new RequestSizeLimitAttribute(RequestLimit));
        ontologies.MapGet(string.Empty, ListAsync);
        ontologies.MapPost(string.Empty, CreateAsync);
        ontologies.MapPost("/import", ImportAsync).RequireRateLimiting(RateLimits.Import);
        ontologies.MapPost("/check", CheckAsync).RequireRateLimiting(RateLimits.Check);
        ontologies.MapGet("/{id:guid}", GetAsync);
        ontologies.MapPut("/{id:guid}", UpdateAsync);
        ontologies.MapPut("/{id:guid}/layout", SaveLayoutAsync).WithMetadata(new RequestSizeLimitAttribute(LayoutRequestLimit)).RequireRateLimiting(RateLimits.Check);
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
            ? TypedResults.Ok(await ToDtoAsync(db, row, cancellationToken))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<OntologyDto>>> CreateAsync(
        OntologyInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await ValidateAsync(input, null, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        var document = string.IsNullOrWhiteSpace(input.Document) ? OntologySerializer.Write(new OntologyDocument { Name = input.Name }, input.Format) : input.Document;
        return await AddAsync(
            input with { Description = ApiEndpoints.Optional(input.Description), Document = document },
            AuditEventTypes.OntologyCreated,
            context,
            db,
            audit,
            timeProvider,
            cancellationToken);
    }

    // A new ontology (created or imported), audited, then each label its document sets below what the detail's name
    // suggests (its overrides), as a lowering in a save is.
    private static async Task<Results<ValidationProblem, Created<OntologyDto>>> AddAsync(
        OntologyInputDto input, string auditType, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var read = OntologySerializer.Read(input.Document, input.Format).Document;
        var personal = read is null ? [] : OntologyLabels.Personal(null, read, await PersonalColumns.FindAsync(db, read, cancellationToken));
        var reason = ApiEndpoints.Optional(input.Reason);

        // An override by name has its reason in the document, which the checks saw to; only what the values say is asked here.
        if (AskWhy(personal, reason) is { } unsaid)
        {
            return unsaid;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new OntologyRecord
        {
            Id = Guid.NewGuid(),
            Name = input.Name,
            Description = input.Description,
            Format = input.Format,
            Document = input.Document,
            CreatedAt = now,
            UpdatedAt = now,
            UpdatedBy = ApiEndpoints.UserName(context),
            Version = 1,
        };
        db.Ontologies.Add(row);
        var actor = ApiEndpoints.Actor(context);
        if (await UniqueNames.SaveAsync(
                () => audit.WriteAsync(new AuditEntry(auditType, actor.UserId, db.CurrentWorkspaceId, row.Name), cancellationToken),
                NameInUse(input.Name),
                ProblemTitle) is { } lost)
        {
            return lost;
        }

        await AuditLoweredAsync(audit, actor, db, row.Name, read is null ? [] : OntologyLabels.Together(OntologyLabels.Overrides(read), personal), reason);
        return TypedResults.Created($"/api/v1/ontologies/{row.Id}", await ToDtoAsync(db, row, cancellationToken));
    }

    // Lowering a label needs a reason (spec §5.5b): the request's, or the override's in the document.
    private static ValidationProblem? AskWhy(List<(string Change, string? Why)> lowered, string? reason) =>
        reason is not null || lowered.TrueForAll(change => change.Why is not null) ? null : TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { ["reason"] = [$"Say why {string.Join(", ", lowered.Where(change => change.Why is null).Select(change => change.Change))} may be shown: lower it on the Data Map's 🔒, or add neurail.sensitivity_override with a reason."] },
            title: ProblemTitle);

    // Each lowered label its own entry (who, when, from, to and why), after the save.
    private static async Task AuditLoweredAsync(
        AuditLog audit, AuditActor actor, NeuRailDbContext db, string name, List<(string Change, string? Why)> lowered, string? reason)
    {
        foreach (var (change, why) in lowered)
        {
            // The log cuts a long subject at its end, where the reason is: shorten what comes before it instead.
            var because = (reason ?? why) is { } given ? $" ({given})" : string.Empty;
            var said = $"{name}: {change}";
            var room = Math.Max(AuditEvent.MaxSubjectLength - because.Length, 40);
            await audit.WriteAsync(
                new AuditEntry(AuditEventTypes.OntologySensitivityLowered, actor.UserId, db.CurrentWorkspaceId, (said.Length > room ? said[..(room - 1)] + "…" : said) + because),
                CancellationToken.None);
        }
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
        var removed = RemovedLabel.Read(row.RemovedLabels);
        var lowered = OntologyLabels.Together(
            OntologyLabels.Lowered(before ?? OntologyDocument.Empty, after, removed),
            OntologyLabels.Personal(before, after, await PersonalColumns.FindAsync(db, after, cancellationToken)));
        if (AskWhy(lowered, ApiEndpoints.Optional(input.Reason)) is { } unsaid)
        {
            return unsaid;
        }

        var oldName = row.Name;
        row.Name = input.Name;
        row.Description = ApiEndpoints.Optional(input.Description);
        row.Format = input.Format;
        row.Document = input.Document;
        row.RemovedLabels = RemovedLabel.Write(OntologyLabels.Removed(removed, before, after));
        row.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        row.UpdatedBy = ApiEndpoints.UserName(context);
        row.Version++;
        var actor = ApiEndpoints.Actor(context);
        var reason = ApiEndpoints.Optional(input.Reason);
        var type = ApiEndpoints.Optional(input.Reset) is null ? AuditEventTypes.OntologyUpdated : AuditEventTypes.OntologyReset;
        var subject = type == AuditEventTypes.OntologyReset ? $"{row.Name}: {input.Reset!.Trim()}" : oldName == row.Name ? row.Name : $"{oldName} → {row.Name}";
        try
        {
            if (await UniqueNames.SaveAsync(
                    () => audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject), cancellationToken),
                    NameInUse(input.Name),
                    ProblemTitle) is { } lost)
            {
                return lost;
            }

            await AuditLoweredAsync(audit, actor, db, row.Name, lowered, reason);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another save took the same version between the read and this write.
            return Conflict();
        }

        return TypedResults.Ok(await ToDtoAsync(db, row, cancellationToken));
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
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologyDeleted, actor.UserId, db.CurrentWorkspaceId, row.Name), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NotFound, Ok<OntologyUsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var name = await db.Ontologies.AsNoTracking().Where(row => row.Id == id).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken);
        return name is null ? TypedResults.NotFound() : TypedResults.Ok(new OntologyUsageDto(await WorkflowsUsingAsync(db, name, cancellationToken)));
    }

    /// <summary>An issue in one line, for a problem's messages.</summary>
    /// <param name="issue">The issue.</param>
    /// <returns>Its code, message and advice.</returns>
    internal static string Describe(ValidationIssue issue) => $"{issue.Code}: {issue.Message} {issue.Recommendation}".Trim();

    private static ValidationProblem DocumentProblem(string field, IEnumerable<ValidationIssue> issues) =>
        TypedResults.ValidationProblem(
            new Dictionary<string, string[]> { [field] = [.. issues.Where(issue => issue.Severity == IssueSeverity.Error).Take(20).Select(Describe)] },
            title: ProblemTitle);

    private static ValidationProblem Problem(string field, string message) => ApiEndpoints.FieldProblem(field, message, ProblemTitle);

    private static ProblemHttpResult Conflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The ontology changed elsewhere.",
        detail: "Someone saved this ontology after you opened it. Reload to see the latest version; your unsaved changes here would be lost.");

    private static string NameInUse(string name) => $"An ontology named \"{name}\" already exists.";

    // Where the graph shows things (spec §5.8). It changes no meaning: no new version, no change time, no audit row, and the
    // last save wins. One update on the row, so it can't get in the way of someone saving the ontology itself.
    private static async Task<Results<NotFound, ValidationProblem, NoContent>> SaveLayoutAsync(
        Guid id, OntologyLayoutDto input, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!OntologyLayout.TryValidate(input.Layout, out var problem))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["layout"] = [problem!] }, title: ProblemTitle);
        }

        var layout = OntologyLayout.Read(input.Layout).Write();
        var saved = await db.Ontologies.Where(row => row.Id == id).ExecuteUpdateAsync(row => row.SetProperty(each => each.Layout, layout), cancellationToken);
        return saved == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }

    // With what people said on the sources of its things and of NeuRail's guess, which the editor may add next. A table
    // that isn't on the map yet has the names they gave it in the guess.
    private static async Task<OntologyDto> ToDtoAsync(NeuRailDbContext db, OntologyRecord row, CancellationToken cancellationToken)
    {
        if (!await db.SourceEdits.AnyAsync(cancellationToken))
        {
            return ToDto(row);
        }

        var document = OntologySerializer.Read(row.Document, row.Format).Document;
        var suggested = row.Suggested is null ? null : OntologySerializer.Read(row.Suggested, OntologyFormat.Yaml).Document;
        var layers = await LayersAsync(db, cancellationToken, document, suggested);
        return layers.Classes.Count == 0 ? ToDto(row) : ToDto(row) with
        {
            Layers = OntologySerializer.Write(layers, OntologyFormat.Yaml),
            Suggested = suggested is null ? null : OntologySerializer.Write(SourceNames.Given(suggested, layers, document), OntologyFormat.Yaml),
        };
    }

    private static Task<OntologyDocument> LayersAsync(NeuRailDbContext db, CancellationToken cancellationToken, params OntologyDocument?[] documents) =>
        WorkspaceOntologies.LayersAsync(
            db,
            new OntologyDocument { Classes = new OntologyMap<OntologyClass>(documents.SelectMany((document, i) => (document?.Classes ?? OntologyMap<OntologyClass>.Empty).Select(pair => KeyValuePair.Create($"{i}:{pair.Key}", pair.Value)))) },
            cancellationToken);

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
        row.Version,
        row.Layout);
}
