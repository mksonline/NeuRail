namespace NeuRail.Web.Hosting;

/// <summary>
/// Sends every page to <c>/setup</c> until the first account exists, and hides <c>/setup</c> (404) afterwards, so
/// registration is closed once the admin is created (R1.6).
/// </summary>
/// <param name="next">The next middleware.</param>
/// <param name="setup">Whether setup is done.</param>
internal sealed class FirstRunMiddleware(RequestDelegate next, SetupState setup)
{
    /// <summary>Redirects or hides as needed, otherwise calls the next middleware.</summary>
    /// <param name="context">The request.</param>
    /// <returns>A task that completes with the request.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        // "/setup/" and "/SETUP" reach the same page, so they are compared without the trailing slash and case.
        var isSetup = string.Equals(request.Path.Value?.TrimEnd('/'), AccountPages.SetupPath, StringComparison.OrdinalIgnoreCase);
        var complete = await setup.IsCompleteAsync(context.RequestAborted).ConfigureAwait(false);
        if (complete && isSetup)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!complete && !isSetup && IsPage(request))
        {
            context.Response.Redirect(AccountPages.SetupPath);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsPage(HttpRequest request) =>
        HttpMethods.IsGet(request.Method)
        && !Path.HasExtension(request.Path.Value)
        && !request.Path.StartsWithSegments("/api")
        && !request.Path.StartsWithSegments("/healthz")
        && !request.Path.StartsWithSegments("/_framework")
        && !request.Path.StartsWithSegments("/_content");
}
