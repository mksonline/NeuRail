using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreKind = NeuRail.Infrastructure.Data.DocumentStoreKind;

namespace NeuRail.Web.Api;

/// <summary>The OneDrive and Google Drive sign-ins of a document store: Connect and the providers' callbacks.</summary>
internal static class DocumentStoreConnectEndpoints
{
    /// <summary>
    /// Maps the OneDrive and Google Drive callbacks. The provider's redirect is a cross-site navigation, so NeuRail's
    /// SameSite=Strict cookie isn't sent: the one-time state alone says which store it is for.
    /// </summary>
    /// <param name="app">The application.</param>
    public static void MapDriveCallbacks(this WebApplication app)
    {
        app.MapGet(DocumentStoreEndpoints.OneDriveCallbackPath, (string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken) =>
                CallbackAsync(StoreKind.OneDrive, state, code, error, context, connector, cancellationToken))
            .AllowAnonymous().RequireRateLimiting(RateLimits.DocumentStore);
        app.MapGet(DocumentStoreEndpoints.GoogleDriveCallbackPath, (string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken) =>
                CallbackAsync(StoreKind.GoogleDrive, state, code, error, context, connector, cancellationToken))
            .AllowAnonymous().RequireRateLimiting(RateLimits.DocumentStore);
    }

    // A top-level navigation from the page (same-site, so signed in): it starts the sign-in and sends the browser to
    // Microsoft.
    internal static async Task<Results<NotFound, ProblemHttpResult, RedirectHttpResult>> ConnectAsync(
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
                ? (options.Value.OneDrive.RedirectUri, DocumentStoreEndpoints.OneDriveCallbackPath)
                : (options.Value.GoogleDrive.RedirectUri, DocumentStoreEndpoints.GoogleDriveCallbackPath);
            var redirectUri = configured ?? $"{request.Scheme}://{request.Host}{request.PathBase}{path}";
            var nonce = CloudSignIns.Random();
            var target = connector.Begin(store, ApiEndpoints.Actor(context).UserId, redirectUri, nonce);
            context.Response.Cookies.Append(DocumentStoreEndpoints.DriveBrowserCookie, nonce, new CookieOptions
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
            return DocumentStoreEndpoints.Problem(exception);
        }
    }

    // Answers with a small page that moves on to the Document Stores page by itself: a navigation started by our own
    // page carries the cookie again. No referrer leaves this page, so the code and state stay out of later requests.
    private static async Task<ContentHttpResult> CallbackAsync(
        StoreKind kind, string? state, string? code, string? error, HttpContext context, CloudDriveConnector connector, CancellationToken cancellationToken)
    {
        var nonce = context.Request.Cookies[DocumentStoreEndpoints.DriveBrowserCookie];
        context.Response.Cookies.Delete(DocumentStoreEndpoints.DriveBrowserCookie, new CookieOptions { Secure = true, Path = "/", SameSite = SameSiteMode.Lax });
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
}
