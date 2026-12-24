using NeuRail.Core.References;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Search;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreKind = NeuRail.Infrastructure.Data.DocumentStoreKind;

namespace NeuRail.Web.Api;

/// <summary>
/// Document stores of the current workspace: <c>/api/v1/document-stores</c> (R1.40, owner decision Q20, DEC-043), and
/// the OneDrive and Google Drive sign-ins' callbacks, <c>/oauth/onedrive</c> and <c>/oauth/google-drive</c>. Answers name
/// a root and a path inside it, never the server's path, and never a token.
/// </summary>
internal static class DocumentStoreEndpoints
{
    /// <summary>The OneDrive sign-in's callback path, registered as the app's redirect URI.</summary>
    public const string OneDriveCallbackPath = "/oauth/onedrive";

    /// <summary>The Google Drive sign-in's callback path, registered as the app's redirect URI (Q15).</summary>
    public const string GoogleDriveCallbackPath = "/oauth/google-drive";

    /// <summary>
    /// The cookie that binds a drive sign-in to the browser that started it: SameSite=Lax, so the provider's top-level
    /// redirect back carries it, and <c>__Host-</c>, so only this host sets it.
    /// </summary>
    public const string DriveBrowserCookie = "__Host-flowchemy-drive"; // cookie name keeps the old Flowchemy name on purpose (DEC-061)

    /// <summary>The most stores a workspace may have.</summary>
    public const int MaxPerWorkspace = 200;

    private const string ProblemTitle = "The document store has problems.";

    /// <summary>Maps the document store endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapDocumentStoreEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/document-stores/setup", Setup);
        api.MapGet("/document-stores", ListAsync);
        api.MapPost("/document-stores", CreateAsync);
        api.MapGet("/document-stores/{id:guid}", GetAsync);
        api.MapPut("/document-stores/{id:guid}", UpdateAsync);
        api.MapDelete("/document-stores/{id:guid}", DeleteAsync);
        api.MapGet("/document-stores/{id:guid}/usage", DocumentStoreFileEndpoints.UsageAsync);
        api.MapGet("/document-stores/{id:guid}/browse", DocumentStoreFileEndpoints.BrowseAsync);
        api.MapPost("/document-stores/{id:guid}/test", TestAsync).RequireRateLimiting(RateLimits.DocumentStore);
        api.MapGet("/document-stores/{id:guid}/connect", DocumentStoreConnectEndpoints.ConnectAsync).RequireRateLimiting(RateLimits.DocumentStore);
        api.MapPost("/document-stores/{id:guid}/files", DocumentStoreFileEndpoints.UploadAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimits.DocumentStore)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(UploadRequestLimit));
        api.MapDelete("/document-stores/{id:guid}/files", DocumentStoreFileEndpoints.DeleteFileAsync);
        api.MapGet("/store-files", DocumentStoreFileEndpoints.DownloadAsync).RequireRateLimiting(RateLimits.DocumentStore);
        api.MapDocumentStoreIndexEndpoints();
    }

    /// <summary>The largest upload request: the largest store file the default settings allow, plus the form's overhead.</summary>
    public const long UploadRequestLimit = (64L * 1024 * 1024) + (64 * 1024);

    private static DocumentStoreDto ToDto(DocumentStore store) => new(
        store.Id,
        store.Name,
        store.Description,
        (Client.Api.DocumentStoreKind)store.Kind,
        store.Root,
        store.Folder,
        store.IncludeSubfolders,
        store.CanAdd,
        store.FileTypeList,
        CloudDriveConnector.Connects(store.Kind) ? store.ProtectedToken is not null : null,
        store.Account,
        ApiEndpoints.Utc(store.CreatedAt),
        ApiEndpoints.Utc(store.UpdatedAt),
        store.Sensitivity);

    private static Ok<DocumentStoreSetupDto> Setup(DocumentStoreRoots roots, IOptions<DocumentStoreOptions> options) =>
        TypedResults.Ok(new DocumentStoreSetupDto(
            [.. roots.All.Select(root => new StoreRootDto(root.Name, root.IsNetwork))],
            options.Value.OneDrive.IsConfigured,
            options.Value.MaxFileBytes,
            StorePaths.DefaultFileTypes,
            options.Value.GoogleDrive.IsConfigured));

    private static async Task<Results<ValidationProblem, Ok<DocumentStorePageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "document stores") is { } problem)
        {
            return problem;
        }

        // Name, description, kind and location: the search finds a store by where it is too.
        var (items, total, served, size) = await ListPaging.PageAsync(
            db.DocumentStores,
            search,
            store => [store.Name, store.Description, store.Root, store.Folder, store.Kind.ToString()],
            rows => rows.OrderBy(store => store.Name, StringComparer.OrdinalIgnoreCase).ThenBy(store => store.Id),
            page,
            pageSize,
            cancellationToken);
        return TypedResults.Ok(new DocumentStorePageDto([.. items.Select(ToDto)], total, served, size));
    }

    private static async Task<Results<NotFound, Ok<DocumentStoreDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken) =>
        await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(store => store.Id == id, cancellationToken) is { } store
            ? TypedResults.Ok(ToDto(store))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<DocumentStoreDto>>> CreateAsync(
        DocumentStoreInputDto input, HttpContext context, NeuRailDbContext db, DocumentStoreRoots roots, IOptions<DocumentStoreOptions> options,
        AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var (errors, folder, types) = await ValidateAsync(input, null, db, roots, options.Value, cancellationToken);
        await ApiEndpoints.CheckCapAsync(db.DocumentStores, MaxPerWorkspace, "document stores", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var store = new DocumentStore { Id = Guid.NewGuid(), Name = input.Name, Kind = (StoreKind)input.Kind, CreatedAt = now };
        Apply(store, input, folder, types, roots, now);
        db.DocumentStores.Add(store);

        // What was known of an earlier one by this name isn't known of this one, least of all what may be shown.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await SourceDescriptionStore.RemoveAsync(db, ReferenceSyntax.Store.Reference(store.Name), cancellationToken);
        if (await SaveAsync(AuditEventTypes.DocumentStoreCreated, store, context, db, audit, cancellationToken) is { } lost)
        {
            return lost;
        }

        await transaction.CommitAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/document-stores/{store.Id}", ToDto(store));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<DocumentStoreDto>>> UpdateAsync(
        Guid id, DocumentStoreInputDto input, HttpContext context, NeuRailDbContext db, DocumentStoreRoots roots, IOptions<DocumentStoreOptions> options,
        AuditLog audit, SearchIndexBuilder indexes, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var (errors, folder, types) = await ValidateAsync(input, store, db, roots, options.Value, cancellationToken);
        if (await DocumentStoreIndexEndpoints.SensitivityProblemAsync(
            store, input.Sensitivity, indexes, cancellationToken) is { } sensitivity)
        {
            errors["sensitivity"] = [sensitivity];
        }
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var before = store.Name;
        Apply(store, input, folder, types, roots, timeProvider.GetUtcNow().UtcDateTime);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await SaveAsync(AuditEventTypes.DocumentStoreUpdated, store, context, db, audit, cancellationToken) is { } lost)
        {
            return lost;
        }

        await SourceDescriptionStore.RenameAsync(
            db, ReferenceSyntax.Store.Reference(before), ReferenceSyntax.Store.Reference(store.Name), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return TypedResults.Ok(ToDto(store));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, FolderStoreProvider folders, AuditLog audit, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        db.DocumentStores.Remove(store);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AuditAsync(AuditEventTypes.DocumentStoreDeleted, store, context, db, audit, cancellationToken);
        await SourceDescriptionStore.RemoveAsync(db, ReferenceSyntax.Store.Reference(store.Name), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // An uploaded-files store's files go with it.
        folders.DeleteUploadsFolder(store);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NotFound, Ok<StoreTestDto>>> TestAsync(
        Guid id, NeuRailDbContext db, DocumentStoreProviders providers, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var result = await providers.For(store.Kind).TestAsync(store, cancellationToken);
        return TypedResults.Ok(new StoreTestDto(result.Success, result.Message));
    }

    /// <summary>The answer for a store failure: its message with the matching status.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>The problem.</returns>
    internal static ProblemHttpResult Problem(DocumentStoreException exception) => TypedResults.Problem(
        exception.Message,
        statusCode: exception.Error switch
        {
            DocumentStoreError.InvalidPath or DocumentStoreError.NotAllowed or DocumentStoreError.TooLarge => StatusCodes.Status400BadRequest,
            DocumentStoreError.NotFound => StatusCodes.Status404NotFound,
            DocumentStoreError.AlreadyExists or DocumentStoreError.NotConnected => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status503ServiceUnavailable,
        },
        title: "The document store can't do that.");

    private static void Apply(DocumentStore store, DocumentStoreInputDto input, string folder, IReadOnlyList<string> types, DocumentStoreRoots roots, DateTime now)
    {
        store.Name = input.Name;
        store.Description = ApiEndpoints.Optional(input.Description);
        store.Root = store.Kind is StoreKind.Local or StoreKind.Network ? roots.Find(input.Root)!.Name : null;
        store.Folder = folder;
        store.Sensitivity = input.Sensitivity;
        store.IncludeSubfolders = input.IncludeSubfolders;
        store.CanAdd = input.CanAdd;
        store.FileTypes = string.Join(',', types);
        store.UpdatedAt = now;
    }

    private static async Task<(Dictionary<string, string[]> Errors, string Folder, IReadOnlyList<string> Types)> ValidateAsync(
        DocumentStoreInputDto input, DocumentStore? existing, NeuRailDbContext db, DocumentStoreRoots roots, DocumentStoreOptions options, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name))
        {
            errors["name"] = [ReferenceNames.Rule];
        }
        else if (await db.DocumentStores.AnyAsync(row => row.Name == input.Name && row.Id != (existing == null ? Guid.Empty : existing.Id), cancellationToken))
        {
            // The column compares without case, so this finds Docs for docs too.
            errors["name"] = [NameInUse(input.Name)];
        }

        var description = input.Description?.Trim();
        if (description?.Length > DocumentStore.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {DocumentStore.MaxDescriptionLength} characters."];
        }
        else if (description?.Any(char.IsControl) == true)
        {
            errors["description"] = ["Keep the description on one line, without control characters."];
        }

        if (!Enum.IsDefined(input.Sensitivity))
        {
            errors["sensitivity"] = ["Choose Public, Internal or Confidential."];
        }

        if (!Enum.IsDefined(input.Kind))
        {
            errors["kind"] = ["Choose a local folder, a network share, uploaded files, OneDrive or Google Drive."];
        }
        else if (existing is not null && (StoreKind)input.Kind != existing.Kind)
        {
            errors["kind"] = ["A store's kind can't change: add a new store instead."];
        }
        else if (input.Kind is Client.Api.DocumentStoreKind.OneDrive or Client.Api.DocumentStoreKind.GoogleDrive or Client.Api.DocumentStoreKind.Uploaded)
        {
            var service = input.Kind switch
            {
                Client.Api.DocumentStoreKind.OneDrive => (Name: "OneDrive", Configured: options.OneDrive.IsConfigured),
                Client.Api.DocumentStoreKind.GoogleDrive => (Name: "Google Drive", Configured: options.GoogleDrive.IsConfigured),
                _ => (Name: "An uploaded-files", Configured: true),
            };
            if (existing is null && !service.Configured)
            {
                errors["kind"] = [$"{service.Name} isn't set up on this server. Ask the administrator."];
            }

            if (input.Root is not null)
            {
                errors["root"] = [input.Kind == Client.Api.DocumentStoreKind.Uploaded ? "An uploaded-files store has no root." : $"A {service.Name} store has no root."];
            }

            if (input.Kind == Client.Api.DocumentStoreKind.Uploaded && !string.IsNullOrWhiteSpace(input.Folder))
            {
                errors["folder"] = ["An uploaded-files store holds its own files: leave the folder empty."];
            }
        }
        else if (roots.Find(input.Root) is not { } root)
        {
            errors["root"] = ["Choose one of the roots the administrator allows."];
        }
        else if (root.IsNetwork != (input.Kind == Client.Api.DocumentStoreKind.Network))
        {
            errors["root"] = [root.IsNetwork ? $"\"{root.Name}\" is a network share: choose the network kind." : $"\"{root.Name}\" is a local folder: choose the local kind."];
        }

        if (!StorePaths.TryNormalize(input.Folder, out var folder, out var folderProblem))
        {
            errors["folder"] = [folderProblem!];
        }
        else if (StorePaths.Names(folder).Any(StorePaths.IsHidden))
        {
            errors["folder"] = ["A store can't be a hidden folder."];
        }

        if (!StorePaths.TryParseFileTypes(input.FileTypes, out var types, out var typesProblem))
        {
            errors["fileTypes"] = [typesProblem!];
        }

        return (errors, folder, types);
    }

    private static string NameInUse(string name) => $"A document store named \"{name}\" already exists.";

    private static Task<ValidationProblem?> SaveAsync(
        string type, DocumentStore store, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken) =>
        UniqueNames.SaveAsync(() => AuditAsync(type, store, context, db, audit, cancellationToken), NameInUse(store.Name), ProblemTitle);

    /// <summary>Writes an audit entry about a store; the audit log saves the change with it, and the subject is the store's name.</summary>
    /// <param name="type">The event type.</param>
    /// <param name="store">The store.</param>
    /// <param name="context">The request.</param>
    /// <param name="db">The database.</param>
    /// <param name="audit">The audit log.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the entry and the change are saved.</returns>
    internal static Task AuditAsync(string type, DocumentStore store, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, store.Name), cancellationToken);
    }
}
