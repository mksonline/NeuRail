using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// <c>POST /api/v1/source-descriptions</c> (R6.7): what NeuRail knows by itself of the table or file a widget reads. It
/// reads a database's catalog or a file's first rows of the caller's workspace, is rate-limited as the credential tests
/// are, and answers with names, types and tags, never a value.
/// </summary>
internal static class SourceDescriptionEndpoints
{
    // A credential's or store's name, a table's with its schema, a sheet's.
    private const int MaxNameLength = 512;

    /// <summary>Maps the endpoint.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapSourceDescriptionEndpoints(this IEndpointRouteBuilder api) =>
        api.MapPost("/source-descriptions", OpenAsync).RequireRateLimiting(RateLimits.CredentialTest);

    private static async Task<Results<NotFound, ValidationProblem, Ok<SourceDescriptionsDto>>> OpenAsync(
        SourceDescriptionRequestDto input, NeuRailDbContext db, SourceDescriber describer, CancellationToken cancellationToken)
    {
        if (Check(input) is { } problem)
        {
            return problem;
        }

        if (db.CurrentWorkspaceId is not { } workspace)
        {
            return TypedResults.NotFound();
        }

        var source = input.Source.Trim();
        try
        {
            if (ReferenceSyntax.Store.HasReferences(source))
            {
                var store = ReferenceSyntax.Store.ReferencedNames(source)[0];
                return !await db.DocumentStores.AnyAsync(row => row.Name == store, cancellationToken)
                    ? TypedResults.NotFound()
                    : TypedResults.Ok(ToDto(await describer.OpenFileAsync(
                        workspace, ReferenceSyntax.Store.Reference(store), SheetPath.Join(input.Path!.Trim(), input.Sheet), cancellationToken)));
            }

            var name = await db.Credentials.Where(row => row.Name == source).Select(row => row.Name).FirstOrDefaultAsync(cancellationToken);
            return name is null
                ? TypedResults.NotFound()
                : TypedResults.Ok(ToDto(await describer.OpenDatabaseAsync(workspace, name, ApiEndpoints.Optional(input.Table), ApiEndpoints.Optional(input.Query), cancellationToken)));
        }
        catch (WidgetException exception)
        {
            return Problem("source", $"{exception.Message} {exception.Recommendation}".Trim());
        }
    }

    private static ValidationProblem? Check(SourceDescriptionRequestDto input)
    {
        if (string.IsNullOrWhiteSpace(input.Source) || input.Source.Length > MaxNameLength || input.Source.Any(char.IsControl))
        {
            return Problem("source", "Name a database credential, or a store as $store:Name.");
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
            each.Change is { } change ? new SourceChangeDto(change.Added, change.Removed, change.Changed) : null))]);

    private static ValidationProblem Problem(string field, string message) => ApiEndpoints.FieldProblem(field, message, "NeuRail can't describe this.");
}
