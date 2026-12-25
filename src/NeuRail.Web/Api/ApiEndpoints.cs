using System.Security.Claims;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>Maps the JSON API under <c>/api/v1</c> and the account endpoints, with their shared rules.</summary>
internal static class ApiEndpoints
{
    /// <summary>
    /// Maps <c>/api/v1</c>: authenticated (fallback policy), antiforgery-checked on every state-changing request, and
    /// limited to <see cref="NeuRailLimits.JsonBytes"/> per request unless an endpoint says otherwise.
    /// </summary>
    /// <param name="app">The application.</param>
    public static void MapNeuRailApi(this WebApplication app)
    {
        var limits = app.Services.GetRequiredService<NeuRailLimits>();
        var api = app.MapGroup("/api/v1")
            .RequireAuthorization()
            .AddEndpointFilter(RequireAntiforgeryAsync)
            .WithMetadata(new RequestSizeLimitAttribute(limits.JsonBytes));
        api.MapProjectEndpoints();
        api.MapProjectTransferEndpoints(limits);
        api.MapWorkflowEndpoints(limits);
        api.MapWorkflowVersionEndpoints();
        api.MapRunEndpoints(limits);
        api.MapRunControlEndpoints();
        api.MapRunLogEndpoints();
        api.MapExecutionEndpoints();
        api.MapTemplateEndpoints();
        api.MapWidgetEndpoints();
        api.MapFileEndpoints(limits);
        api.MapCredentialEndpoints();
        api.MapVariableEndpoints();
        api.MapApiKeyEndpoints();
        api.MapAssistantEndpoints();
        api.MapDocumentStoreEndpoints();
        api.MapOntologyEndpoints();
        api.MapSourceDescriptionEndpoints();
        api.MapToolEndpoints();
        api.MapEnvironmentEndpoints();
        api.MapLimitsEndpoints();
        api.MapPreferencesEndpoints();
        api.MapConversationEndpoints();
        api.MapPinEndpoints();
        api.MapArtifactEndpoints();
        api.MapAccountApiEndpoints();
        app.MapDriveCallbacks();
    }

    /// <summary>Maps sign-out: a form post with its antiforgery token.</summary>
    /// <param name="app">The application.</param>
    public static void MapAccountEndpoints(this WebApplication app) =>
        app.MapPost(AccountPages.LogoutPath, async (SignInManager<Infrastructure.Data.NeuRailUser> signIn) =>
            {
                await signIn.SignOutAsync();
                return TypedResults.LocalRedirect("~" + AccountPages.LoginPath);
            })
            .AddEndpointFilter(RequireAntiforgeryAsync);

    /// <summary>
    /// Marks a time read from the database as UTC, which it is: SQLite gives it back without a kind, and the JSON
    /// should say <c>Z</c> so clients don't take it for local time.
    /// </summary>
    /// <param name="value">A UTC time from the database.</param>
    /// <returns>The same time with <see cref="DateTimeKind.Utc"/>.</returns>
    public static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    /// <summary>An optional text as stored: trimmed, and blank text as no value.</summary>
    /// <param name="text">The text from the request.</param>
    /// <returns>The trimmed text, or <see langword="null"/> when it is missing or blank.</returns>
    public static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>A 400 with one problem on one field.</summary>
    /// <param name="field">The field.</param>
    /// <param name="message">What is wrong with it and what to do.</param>
    /// <param name="title">What has the problem, as a sentence.</param>
    /// <returns>The answer.</returns>
    public static ValidationProblem FieldProblem(string field, string message, string title) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, title: title);

    /// <summary>
    /// Refuses a new row when the workspace already has <paramref name="max"/> of them: the lists are served from memory
    /// (<see cref="ListPaging.PageAsync"/>), so each kind of row has a cap. The problem goes on the name field.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="rows">The workspace's rows.</param>
    /// <param name="max">The cap.</param>
    /// <param name="items">What the rows are, in words, such as "variables".</param>
    /// <param name="errors">The request's problems, to add to.</param>
    /// <param name="cancellationToken">Cancels the count.</param>
    /// <returns>A task that completes when the rows are counted.</returns>
    public static async Task CheckCapAsync<T>(IQueryable<T> rows, int max, string items, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (await rows.CountAsync(cancellationToken) >= max)
        {
            errors["name"] = [$"A workspace may have at most {max} {items}. Delete some first."];
        }
    }

    /// <summary>Who makes the request, for the audit log.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The user id; never the client address, which the audit log doesn't keep.</returns>
    public static AuditActor Actor(HttpContext context) =>
        new(context.User.FindFirstValue(ClaimTypes.NameIdentifier));

    /// <summary>The user's name, as rows keep who changed them last.</summary>
    /// <param name="context">The request.</param>
    /// <returns>The name, or <see langword="null"/>.</returns>
    public static string? UserName(HttpContext context) =>
        context.User.Identity?.Name is { Length: > 0 } name ? name[..Math.Min(name.Length, OntologyRecord.MaxUpdatedByLength)] : null;

    /// <summary>Whether the request's user is an administrator.</summary>
    /// <param name="user">The request's user.</param>
    /// <returns><see langword="true"/> with the administrator claim.</returns>
    public static bool IsAdministrator(ClaimsPrincipal user) => user.HasClaim(WorkspaceClaimsPrincipalFactory.AdministratorClaim, "true");

    /// <summary>
    /// A lifecycle event of a project, a workflow or a run (R4.10): who, in which workspace, about which ids. The subject
    /// and the details hold ids, hashes, counts and statuses only.
    /// </summary>
    /// <param name="type">One of the <see cref="AuditEventTypes"/>.</param>
    /// <param name="context">The request, for the actor.</param>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="subject">The ids the event is about, such as a project id.</param>
    /// <param name="details">Ids, hashes, counts and statuses.</param>
    /// <returns>The entry to write.</returns>
    public static AuditEntry Lifecycle(string type, HttpContext context, Infrastructure.Data.NeuRailDbContext db, string subject, Dictionary<string, object?>? details = null)
    {
        var actor = Actor(context);
        return new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, subject) { Details = details };
    }

    private static async ValueTask<object?> RequireAntiforgeryAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
            && !await http.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The request is missing its antiforgery token.",
                detail: "Reload the page and try again.");
        }

        return await next(context);
    }
}
