using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// <c>POST /api/v1/source-descriptions</c> (R6.7): what is known of the table or file a widget reads. It reads a database's catalog or a file's first rows of the caller's workspace, is rate-limited as the credential tests
/// are, and answers with names, types and tags, never a value. <c>PUT</c> saves what a person says about it (R6.8): only
/// what differs from NeuRail's own description is kept, a lowered tag needs a reason and is audited, and a save on
/// something older is refused (409).
/// </summary>
internal static class SourceDescriptionEndpoints
{
    // A credential's or store's name, a table's with its schema, a sheet's.
    private const int MaxNameLength = 512;

    private const int MaxMessages = 20;

    private const string SaveTitle = "This can't be saved.";

    // A document of MaxBytes escaped in JSON can take several times its size.
    private const long SaveLimit = 4L * OntologyLimits.MaxBytes;

    /// <summary>Maps the endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapSourceDescriptionEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapPost("/source-descriptions", OpenAsync).RequireRateLimiting(RateLimits.CredentialTest);
        api.MapPut("/source-descriptions", SaveAsync).WithMetadata(new RequestSizeLimitAttribute(SaveLimit)).RequireRateLimiting(RateLimits.CredentialTest);
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<SourceDescriptionsDto>>> OpenAsync(
        SourceDescriptionRequestDto input, NeuRailDbContext db, SourceDescriber describer, CancellationToken cancellationToken)
    {
        if (Check(input) is { } problem)
        {
            return problem;
        }

        if (db.CurrentWorkspaceId is not { } workspace || await FindAsync(input.Source, db, cancellationToken) is not { } source)
        {
            return TypedResults.NotFound();
        }

        try
        {
            return TypedResults.Ok(ToDto(ReferenceSyntax.Store.HasReferences(source)
                ? await describer.OpenFileAsync(workspace, source, SheetPath.Join(input.Path!.Trim(), input.Sheet), cancellationToken)
                : await describer.OpenDatabaseAsync(workspace, source, ApiEndpoints.Optional(input.Table), ApiEndpoints.Optional(input.Query), cancellationToken)));
        }
        catch (WidgetException exception)
        {
            return Problem("source", $"{exception.Message} {exception.Recommendation}".Trim());
        }
    }

    // The edits and the audit's entry are one save; the source's own name is what it is stored under.
    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Ok<SourceDescriptionsDto>>> SaveAsync(
        SourceDocumentInputDto input, HttpContext context, NeuRailDbContext db, SourceDescriber describer, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (Check(input) is { } problem)
        {
            return problem;
        }

        if (db.CurrentWorkspaceId is not { } workspace || await FindAsync(input.Source, db, cancellationToken) is not { } source)
        {
            return TypedResults.NotFound();
        }

        // A lowered tag with no reason is said below, on its own field.
        var read = OntologyValidator.Default.Check(input.Document, input.Format);
        var refused = read.Issues.Where(issue => issue.Severity == IssueSeverity.Error && issue.Code != IssueCodes.SensitivityLoweredWithoutReason).ToList();
        if (read.Document is not { } document || refused.Count > 0)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["document"] = [.. refused.Take(MaxMessages).Select(OntologyEndpoints.Describe)] }, title: SaveTitle);
        }

        try
        {
            var save = await describer.EditAsync(
                db, workspace, source, document, [.. input.Objects.Select(each => new OpenedObject(each.Name, each.Version, each.Described))],
                ApiEndpoints.UserName(context), timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
            if (save.IsConflict)
            {
                return Conflict();
            }

            if (save.Problems.Count > 0 || save.Unreasoned.Count > 0)
            {
                var errors = new Dictionary<string, string[]>();
                if (save.Problems.Count > 0)
                {
                    errors["document"] = [.. save.Problems.Take(MaxMessages)];
                }

                if (save.Unreasoned.Count > 0)
                {
                    errors["reason"] = [$"Say why {string.Join(", ", save.Unreasoned.Take(MaxMessages))} may be shown: tick Confidential in its settings and untick it again, which asks for the reason, or add neurail.sensitivity_override with a reason of at most 500 characters."];
                }

                return TypedResults.ValidationProblem(errors, title: SaveTitle);
            }

            if (save.Changed.Count > 0)
            {
                // The edits and all that the audit says of them are kept together, or not at all.
                var actor = ApiEndpoints.Actor(context);
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await audit.WriteAsync(new AuditEntry(AuditEventTypes.SourceEdited, actor.UserId, workspace, $"{source}: {string.Join(", ", save.Changed)}"), cancellationToken);
                foreach (var (change, why) in save.Lowered)
                {
                    await audit.WriteAsync(new AuditEntry(AuditEventTypes.OntologySensitivityLowered, actor.UserId, workspace, $"{source}: {change} ({why})"), cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }

        }
        catch (WidgetException exception)
        {
            return Problem("source", $"{exception.Message} {exception.Recommendation}".Trim());
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(exception))
        {
            // Another save came between the read and this write.
            return Conflict();
        }

        try
        {
            return TypedResults.Ok(ToDto(await describer.OpenAsync(workspace, source, [.. input.Objects.Select(each => each.Name)], cancellationToken)));
        }
        catch (WidgetException exception)
        {
            return Problem("source", $"It is saved, but the source couldn't be read again. {exception.Message} Close this and press Ontology again.");
        }
    }

    // The source as this workspace writes it, or null when it has none by that name.
    private static async Task<string?> FindAsync(string named, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var source = named.Trim();
        if (!ReferenceSyntax.Store.HasReferences(source))
        {
            return await db.Credentials.Where(row => row.Name == source).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken);
        }

        var store = ReferenceSyntax.Store.ReferencedNames(source)[0];
        return await db.DocumentStores.Where(row => row.Name == store).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken) is { } name
            ? ReferenceSyntax.Store.Reference(name)
            : null;
    }

    private static ProblemHttpResult Conflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "The source changed elsewhere.",
        detail: "Someone saved this, or the table or file changed, after you opened it. Open it again to see how it is now; your unsaved changes here would be lost.");

    private static ValidationProblem? Check(SourceDocumentInputDto input)
    {
        if (CheckSource(input.Source) is { } problem)
        {
            return problem;
        }

        var isFile = ReferenceSyntax.Store.HasReferences(input.Source);
        if ((isFile && ReferenceSyntax.Store.ReferencedNames(input.Source).Count != 1)
            || input.Objects is not { Count: > 0 and <= SourceDescriber.MaxTables } objects || (isFile && objects.Count != 1)
            || objects.Any(each => string.IsNullOrWhiteSpace(each?.Name) || each.Name.Length > SourceDescription.MaxNameLength || string.IsNullOrEmpty(each.Described))
            || objects.DistinctBy(each => each.Name).Count() != objects.Count)
        {
            return Problem("objects", $"Send the tables that were opened, 1 to {SourceDescriber.MaxTables}, or the one file.");
        }

        return !Enum.IsDefined(input.Format) ? Problem("format", "Choose yaml or json.")
            : string.IsNullOrWhiteSpace(input.Document) || Encoding.UTF8.GetByteCount(input.Document) > OntologyLimits.MaxBytes
                ? Problem("document", $"Send the document, at most {OntologyLimits.MaxBytes / 1024} KB.")
                : null;
    }

    private static ValidationProblem? CheckSource(string? source) =>
        string.IsNullOrWhiteSpace(source) || source.Length > MaxNameLength || source.Any(char.IsControl)
            ? Problem("source", "Name a database credential, or a store as $store:Name.")
            : null;

    private static ValidationProblem? Check(SourceDescriptionRequestDto input)
    {
        if (CheckSource(input.Source) is { } problem)
        {
            return problem;
        }

        if (ReferenceSyntax.Store.HasReferences(input.Source))
        {
            return ReferenceSyntax.Store.ReferencedNames(input.Source).Count != 1 || string.IsNullOrWhiteSpace(input.Path) || input.Path.Length > SourceDescription.MaxNameLength
                || input.Sheet?.Length > MaxNameLength || input.Table is not null || input.Query is not null
                ? Problem("path", "Give one store and the CSV or Excel file in it.")
                : null;
        }

        if (string.IsNullOrWhiteSpace(input.Table) == string.IsNullOrWhiteSpace(input.Query) || input.Path is not null || input.Sheet is not null)
        {
            return Problem("table", "Give the table, or a SELECT, of the database.");
        }

        return input.Table?.Length > MaxNameLength ? Problem("table", $"Keep the table's name to {MaxNameLength} characters.")
            : input.Query?.Length > DataTableQuery.MaxSqlLength ? Problem("query", $"Keep the SELECT to {DataTableQuery.MaxSqlLength} characters.")
            : null;
    }

    private static SourceDescriptionsDto ToDto(SourceDescriptions opened) => new(
        OntologySerializer.Write(opened.Document, OntologyFormat.Yaml),
        [.. opened.Objects.Select(each => new SourceObjectDto(
            each.Thing,
            each.Source,
            each.Name,
            ApiEndpoints.Utc(each.DescribedAt),
            each.ValuesSeen,
            each.Tags,
            each.Change is { } change ? new SourceChangeDto(change.Added, change.Removed, change.Changed) : null,
            each.Version,
            each.Described,
            each.Review?.Moved == true,
            [.. (each.Review?.Marks ?? []).Select(mark => new ColumnMarkDto(mark.Column, mark.IsGone, mark.WasWords, mark.NowWords))]))],
        OntologySerializer.Write(opened.Generated, OntologyFormat.Yaml),
        opened.More);

    private static ValidationProblem Problem(string field, string message) => ApiEndpoints.FieldProblem(field, message, "NeuRail can't describe this.");
}
