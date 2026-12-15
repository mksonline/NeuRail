using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Search;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using StoreSensitivity = NeuRail.Infrastructure.Data.StoreSensitivity;

namespace NeuRail.Web.Api;

/// <summary>
/// A document store's search index (R2.1, R2.8): <c>/api/v1/document-stores/{id}/index</c> to read, set and remove it,
/// and <c>…/index/build</c> to build or refresh it.
/// </summary>
internal static class DocumentStoreIndexEndpoints
{
    private const string ProblemTitle = "The search index has problems.";

    /// <summary>Maps the endpoints.</summary>
    /// <param name="api">The authorized API group.</param>
    public static void MapDocumentStoreIndexEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/document-stores/{id:guid}/index", GetAsync);
        api.MapPut("/document-stores/{id:guid}/index", SetAsync);
        api.MapDelete("/document-stores/{id:guid}/index", RemoveAsync);
        api.MapPost("/document-stores/{id:guid}/index/build", BuildAsync).RequireRateLimiting(RateLimits.DocumentStore);
    }

    /// <summary>The problem with a store's index credential if the store becomes Confidential, for the store's own form.</summary>
    /// <param name="store">The store.</param>
    /// <param name="sensitivity">Its new sensitivity.</param>
    /// <param name="builder">Checks the credential.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static async Task<string?> SensitivityProblemAsync(
        DocumentStore store, StoreSensitivity sensitivity, SearchIndexBuilder builder, CancellationToken cancellationToken) =>
        sensitivity == StoreSensitivity.Confidential && !string.IsNullOrEmpty(store.IndexCredential)
            && await builder.CheckCredentialAsync(store, store.IndexCredential, cancellationToken, sensitivity) is { } problem
            ? problem + " Choose a local model for its search index first."
            : null;

    private static async Task<SearchIndexDto> ToDtoAsync(DocumentStore store, IVectorIndex index, CancellationToken cancellationToken)
    {
        var counts = await index.CountAsync(store.Id, cancellationToken);
        return new SearchIndexDto(store.IndexCredential, store.IndexModel, store.IndexedAt, counts.Files, counts.Chunks);
    }

    private static async Task<Results<NotFound, Ok<SearchIndexDto>>> GetAsync(Guid id, NeuRailDbContext db, IVectorIndex index, CancellationToken cancellationToken) =>
        await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is { } store
            ? TypedResults.Ok(await ToDtoAsync(store, index, cancellationToken))
            : TypedResults.NotFound();

    // A new connection or model makes the old vectors useless: they are removed, and the next build starts over.
    private static async Task<Results<NotFound, ValidationProblem, Ok<SearchIndexDto>>> SetAsync(
        Guid id, SearchIndexInputDto input, HttpContext context, NeuRailDbContext db, IVectorIndex index, SearchIndexBuilder builder,
        AuditLog audit, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var credential = input.Credential?.Trim() ?? string.Empty;
        var model = input.Model?.Trim() ?? string.Empty;
        var errors = new Dictionary<string, string[]>();
        if (credential.Length == 0)
        {
            errors["credential"] = ["Choose the connection that makes the embeddings."];
        }
        else if (await builder.CheckCredentialAsync(store, credential, cancellationToken) is { } problem)
        {
            errors["credential"] = [problem];
        }

        if (model.Length is 0 or > DocumentStore.MaxModelLength || model.Any(char.IsControl))
        {
            errors["model"] = [$"Write the embedding model's name, at most {DocumentStore.MaxModelLength} characters, such as nomic-embed-text."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        if (!string.Equals(store.IndexCredential, credential, StringComparison.Ordinal) || !string.Equals(store.IndexModel, model, StringComparison.Ordinal))
        {
            await index.ClearAsync(store.Id, cancellationToken);
            store.IndexedAt = null;
        }

        store.IndexCredential = credential;
        store.IndexModel = model;
        await DocumentStoreEndpoints.AuditAsync(AuditEventTypes.DocumentStoreUpdated, store, context, db, audit, cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(store, index, cancellationToken));
    }

    private static async Task<Results<NotFound, NoContent>> RemoveAsync(
        Guid id, HttpContext context, NeuRailDbContext db, IVectorIndex index, AuditLog audit, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        await index.ClearAsync(store.Id, cancellationToken);
        store.IndexCredential = null;
        store.IndexModel = null;
        store.IndexedAt = null;
        await DocumentStoreEndpoints.AuditAsync(AuditEventTypes.DocumentStoreUpdated, store, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<IndexBuildDto>>> BuildAsync(
        Guid id, NeuRailDbContext db, IVectorIndex index, SearchIndexBuilder builder, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        IndexBuildResult result;
        try
        {
            result = await builder.BuildAsync(store, cancellationToken);
        }
        catch (DocumentStoreException exception)
        {
            return DocumentStoreEndpoints.Problem(exception);
        }
        catch (WidgetException exception)
        {
            // The embedding model can't be reached: the message names the credential and what to check, never a secret.
            return TypedResults.Problem(exception.Message + " " + exception.Recommendation, statusCode: StatusCodes.Status503ServiceUnavailable, title: "The search index wasn't built.");
        }

        return TypedResults.Ok(new IndexBuildDto(
            result.Files,
            result.Indexed,
            result.Unchanged,
            result.Removed,
            await ToDtoAsync(store, index, cancellationToken),
            [.. result.Problems.Select(problem => new IndexFileProblemDto(problem.Path, problem.Message))],
            Math.Round(result.Took.TotalSeconds, 1)));
    }
}
