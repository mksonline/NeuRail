using NeuRail.Core.Data;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Search;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreKind = NeuRail.Infrastructure.Data.DocumentStoreKind;

namespace NeuRail.Web.Api;

/// <summary>The files of a document store: upload, delete, browse and usage (mapped by <see cref="DocumentStoreEndpoints"/>).</summary>
internal static class DocumentStoreFileEndpoints
{
    // An upload to an uploaded-files store, into its top folder or a folder in it. The antiforgery token is checked by
    // the API group's filter (header), so form binding doesn't check it again.
    internal static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Created<StoreEntryDto>>> UploadAsync(
        Guid id, string? folder, IFormFile? file, HttpContext context, NeuRailDbContext db, DocumentStoreProviders providers,
        IOptions<DocumentStoreOptions> options, AuditLog audit, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var fileName = FileEndpoints.FileNameOf(file);
        var limit = options.Value.MaxFileBytes;
        var problem = store.Kind != StoreKind.Uploaded ? "Only uploaded-files stores take uploads."
            : file is null || file.Length == 0 ? "Choose a file that isn't empty."
            : file.Length > limit ? $"The file is larger than {limit / (1024 * 1024.0):0.#} MB, the limit."
            : fileName.Length == 0 || fileName.Any(char.IsControl) ? "The file name is empty or has control characters."
            : null;
        if (problem is not null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = [problem] }, title: "The file can't be uploaded.");
        }

        var path = string.IsNullOrWhiteSpace(folder) ? fileName : $"{folder.Trim().Trim('/')}/{fileName}";
        try
        {
            await using var content = file!.OpenReadStream();
            await providers.For(store.Kind).UploadAsync(store, path, content, cancellationToken);
        }
        catch (DocumentStoreException exception)
        {
            return DocumentStoreEndpoints.Problem(exception);
        }

        await AuditFileAsync(AuditEventTypes.DocumentStoreFileAdded, store, path, context, db, audit, cancellationToken);
        StorePaths.TryNormalize(path, out var normalized, out _);
        return TypedResults.Created(
            $"/api/v1/document-stores/{id}/browse", new StoreEntryDto(fileName, normalized, false, file!.Length, null));
    }

    internal static async Task<Results<NotFound, ProblemHttpResult, NoContent>> DeleteFileAsync(
        Guid id, string? path, HttpContext context, NeuRailDbContext db, FolderStoreProvider folders, IVectorIndex index, AuditLog audit,
        CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            folders.DeleteUpload(store, path ?? string.Empty);
        }
        catch (DocumentStoreException exception)
        {
            return DocumentStoreEndpoints.Problem(exception);
        }

        // Its passages leave the search index with it (R2.1); DeleteUpload accepted the path, so it normalizes.
        StorePaths.TryNormalize(path, out var normalized, out _);
        await index.RemoveFilesAsync(store.Id, [normalized], cancellationToken);
        await AuditFileAsync(AuditEventTypes.DocumentStoreFileDeleted, store, path!, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// One file of a store by the store's name, as a joined row names a photo (R6.13): the store's own path and type rules,
    /// always as bytes to save, never as a page, and audited. A file of rows and a Confidential store's files are refused:
    /// a run masks what they hold.
    /// </summary>
    internal static async Task<IResult> DownloadAsync(
        string? store, string? path, HttpContext context, NeuRailDbContext db, DocumentStoreProviders providers, AuditLog audit, CancellationToken cancellationToken)
    {
        // Tracked: a OneDrive refresh may renew the stored token.
        var row = await db.DocumentStores.FirstOrDefaultAsync(each => each.Name == store, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        StorePaths.TryNormalize(path, out var file, out _);
        if (row.Sensitivity == Sensitivity.Confidential || StorePaths.HoldsRows(file))
        {
            return TypedResults.Problem(
                row.Sensitivity == Sensitivity.Confidential ? "This store is Confidential, so NeuRail doesn't hand out its files." : "NeuRail reads this file's rows and masks what is Confidential in them, so it doesn't hand out the file.",
                statusCode: StatusCodes.Status403Forbidden,
                title: "The file can't be downloaded.");
        }

        Stream content;
        try
        {
            content = await providers.For(row.Kind).OpenReadAsync(row, path ?? string.Empty, cancellationToken);
        }
        catch (DocumentStoreException exception)
        {
            return DocumentStoreEndpoints.Problem(exception);
        }

        try
        {
            await AuditFileAsync(AuditEventTypes.DocumentStoreFileDownloaded, row, file, context, db, audit, cancellationToken);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }

        context.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Stream(content, "application/octet-stream", StorePaths.Names(file)[^1]);
    }

    // The subject is the store's name and the file's path inside it, cut to the audit subject's length.
    private static Task AuditFileAsync(
        string type, DocumentStore store, string path, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        var subject = $"{store.Name}: {path}";
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject), cancellationToken);
    }

    // The projects whose saved workflows refer to the store in any text, for the delete confirmation (section K).
    internal static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        return store is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new UsageDto(await ReferenceUsage.ProjectsAsync(db, ReferenceSyntax.Store, store.Name, cancellationToken)));
    }

    internal static async Task<Results<NotFound, ProblemHttpResult, Ok<StoreBrowseDto>>> BrowseAsync(
        Guid id, string? path, NeuRailDbContext db, DocumentStoreProviders providers, CancellationToken cancellationToken)
    {
        // Tracked: a OneDrive refresh may renew the stored token.
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            var entries = await providers.For(store.Kind).BrowseAsync(store, path, cancellationToken);
            StorePaths.TryNormalize(path, out var folder, out _);
            return TypedResults.Ok(new StoreBrowseDto(folder, [.. entries.Select(entry => new StoreEntryDto(entry.Name, entry.Path, entry.IsFolder, entry.Size, entry.ModifiedAt))]));
        }
        catch (DocumentStoreException exception)
        {
            return DocumentStoreEndpoints.Problem(exception);
        }
    }
}
