using NeuRail.Core.References;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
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
        api.MapGet("/document-stores/{id:guid}/usage", UsageAsync);
        api.MapGet("/document-stores/{id:guid}/browse", BrowseAsync);
        api.MapPost("/document-stores/{id:guid}/test", TestAsync).RequireRateLimiting(RateLimits.DocumentStore);
        api.MapGet("/document-stores/{id:guid}/connect", ConnectAsync).RequireRateLimiting(RateLimits.DocumentStore);
        api.MapPost("/document-stores/{id:guid}/files", UploadAsync)
            .DisableAntiforgery()
            .RequireRateLimiting(RateLimits.DocumentStore)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(UploadRequestLimit));
        api.MapDelete("/document-stores/{id:guid}/files", DeleteFileAsync);
    }

    /// <summary>The largest upload request: the largest store file the default settings allow, plus the form's overhead.</summary>
    public const long UploadRequestLimit = (64L * 1024 * 1024) + (64 * 1024);

    /// <summary>
    /// Maps the OneDrive and Google Drive callbacks. The provider's redirect is a cross-site navigation, so NeuRail's
    /// SameSite=Strict cookie isn't sent: the one-time state alone says which store it is for.
    /// </summary>
    /// <param name="app">The application.</param>
    public static void MapDriveCallbacks(this WebApplication app)
    {
        app.MapGet(OneDriveCallbackPath, (string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken) =>
                CallbackAsync(StoreKind.OneDrive, state, code, error, context, connector, cancellationToken))
            .AllowAnonymous().RequireRateLimiting(RateLimits.DocumentStore);
        app.MapGet(GoogleDriveCallbackPath, (string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken) =>
                CallbackAsync(StoreKind.GoogleDrive, state, code, error, context, connector, cancellationToken))
            .AllowAnonymous().RequireRateLimiting(RateLimits.DocumentStore);
    }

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
        (Client.Api.StoreSensitivity)store.Sensitivity);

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
        if (await SaveAsync(AuditEventTypes.DocumentStoreCreated, store, context, db, audit, cancellationToken) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/document-stores/{store.Id}", ToDto(store));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<DocumentStoreDto>>> UpdateAsync(
        Guid id, DocumentStoreInputDto input, HttpContext context, NeuRailDbContext db, DocumentStoreRoots roots, IOptions<DocumentStoreOptions> options,
        AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var (errors, folder, types) = await ValidateAsync(input, store, db, roots, options.Value, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        Apply(store, input, folder, types, roots, timeProvider.GetUtcNow().UtcDateTime);
        if (await SaveAsync(AuditEventTypes.DocumentStoreUpdated, store, context, db, audit, cancellationToken) is { } lost)
        {
            return lost;
        }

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
        await AuditAsync(AuditEventTypes.DocumentStoreDeleted, store, context, db, audit, cancellationToken);

        // An uploaded-files store's files go with it.
        folders.DeleteUploadsFolder(store);
        return TypedResults.NoContent();
    }

    // An upload to an uploaded-files store, into its top folder or a folder in it. The antiforgery token is checked by
    // the API group's filter (header), so form binding doesn't check it again.
    private static async Task<Results<NotFound, ValidationProblem, ProblemHttpResult, Created<StoreEntryDto>>> UploadAsync(
        Guid id, string? folder, IFormFile? file, HttpContext context, NeuRailDbContext db, DocumentStoreProviders providers,
        IOptions<DocumentStoreOptions> options, AuditLog audit, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        var fileName = Path.GetFileName((file?.FileName ?? string.Empty).Replace('\\', '/'));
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
            return Problem(exception);
        }

        await AuditFileAsync(AuditEventTypes.DocumentStoreFileAdded, store, path, context, db, audit, cancellationToken);
        StorePaths.TryNormalize(path, out var normalized, out _);
        return TypedResults.Created(
            $"/api/v1/document-stores/{id}/browse", new StoreEntryDto(fileName, normalized, false, file!.Length, null));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, NoContent>> DeleteFileAsync(
        Guid id, string? path, HttpContext context, NeuRailDbContext db, FolderStoreProvider folders, AuditLog audit, CancellationToken cancellationToken)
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
            return Problem(exception);
        }

        await AuditFileAsync(AuditEventTypes.DocumentStoreFileDeleted, store, path!, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The subject is the store's name and the file's path inside it, cut to the audit subject's length.
    private static Task AuditFileAsync(
        string type, DocumentStore store, string path, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        var subject = $"{store.Name}: {path}";
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject, actor.IpAddress), cancellationToken);
    }

    // The projects whose saved workflows refer to the store in any text, for the delete confirmation (section K).
    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        return store is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new UsageDto(await ReferenceUsage.ProjectsAsync(db, ReferenceSyntax.Store, store.Name, cancellationToken)));
    }

    private static async Task<Results<NotFound, ProblemHttpResult, Ok<StoreBrowseDto>>> BrowseAsync(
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
            return Problem(exception);
        }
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

    // A top-level navigation from the page (same-site, so signed in): it starts the sign-in and sends the browser to
    // Microsoft.
    private static async Task<Results<NotFound, ProblemHttpResult, RedirectHttpResult>> ConnectAsync(
        Guid id, HttpContext context, NeuRailDbContext db, CloudDriveConnector connector, IOptions<DocumentStoreOptions> options, CancellationToken cancellationToken)
    {
        var store = await db.DocumentStores.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (store is null)
        {
            return TypedResults.NotFound();
        }

        if (!CloudDriveConnector.Connects(store.Kind))
        {
            return TypedResults.Problem("Only OneDrive and Google Drive stores connect.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var request = context.Request;
            var (configured, path) = store.Kind == StoreKind.OneDrive
                ? (options.Value.OneDrive.RedirectUri, OneDriveCallbackPath)
                : (options.Value.GoogleDrive.RedirectUri, GoogleDriveCallbackPath);
            var redirectUri = configured ?? $"{request.Scheme}://{request.Host}{request.PathBase}{path}";
            var nonce = CloudSignIns.Random();
            var target = connector.Begin(store, ApiEndpoints.Actor(context).UserId, redirectUri, nonce);
            context.Response.Cookies.Append(DriveBrowserCookie, nonce, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                MaxAge = CloudSignIns.Lifetime,
                IsEssential = true,
            });
            return TypedResults.Redirect(target.AbsoluteUri);
        }
        catch (DocumentStoreException exception)
        {
            return Problem(exception);
        }
    }

    // Answers with a small page that moves on to the Document Stores page by itself: a navigation started by our own
    // page carries the cookie again. No referrer leaves this page, so the code and state stay out of later requests.
    private static async Task<ContentHttpResult> CallbackAsync(
        StoreKind kind, string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken)
    {
        var nonce = context.Request.Cookies[DriveBrowserCookie];
        context.Response.Cookies.Delete(DriveBrowserCookie, new CookieOptions { Secure = true, Path = "/", SameSite = SameSiteMode.Lax });
        var outcome = await connector.CompleteAsync(kind, state, code, error, nonce, context.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        var (service, query) = kind == StoreKind.OneDrive ? ("OneDrive", "onedrive") : ("Google Drive", "googledrive");
        var (word, text) = outcome switch
        {
            CloudConnectOutcome.Connected => ("connected", $"{service} is connected."),
            CloudConnectOutcome.Cancelled => ("cancelled", $"The {service} sign-in was cancelled."),
            CloudConnectOutcome.Expired => ("expired", "This sign-in link has expired or was already used."),
            _ => ("failed", $"{service} couldn't be connected."),
        };
        var target = $"{context.Request.PathBase}/document-stores?{query}={word}";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        var html = $"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><meta name="referrer" content="no-referrer"><meta http-equiv="refresh" content="0;url={target}">
            <title>{service} · NeuRail</title></head>
            <body><p>{text} <a href="{target}">Back to Document Stores</a></p></body></html>
            """;
        return TypedResults.Content(html, "text/html; charset=utf-8");
    }

    private static ProblemHttpResult Problem(DocumentStoreException exception) => TypedResults.Problem(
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
        store.Sensitivity = (Infrastructure.Data.StoreSensitivity)input.Sensitivity;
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

    // The audit log saves the change with its entry; the subject is the store's name.
    private static Task AuditAsync(string type, DocumentStore store, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, store.Name, actor.IpAddress), cancellationToken);
    }
}
