using NeuRail.Core.References;
using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// The credentials of the current workspace's vault: <c>/api/v1/api-keys</c> (R1.39, R10.1, DEC-042, DEC-171). Each is
/// a name, a secret, the hosts it may go to and its limits; an HTTP request names one as <c>$api:Name</c>, an assistant
/// by its name. A value goes in once, encrypted by <see cref="ApiKeyVault"/>, and never comes back out: no response,
/// problem, log line or audit entry carries it. The name can't change; the value can be replaced, and a host is added
/// only together with the value (R10.3).
/// </summary>
internal static class ApiKeyEndpoints
{
    /// <summary>The most API keys a workspace may have.</summary>
    public const int MaxPerWorkspace = 200;

    private const string ProblemTitle = "The API key has problems.";

    /// <summary>Maps the API key endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapApiKeyEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/api-keys", ListAsync);
        api.MapPost("/api-keys", CreateAsync);
        api.MapGet("/api-keys/{id:guid}", GetAsync);
        api.MapPut("/api-keys/{id:guid}", UpdateAsync);
        api.MapDelete("/api-keys/{id:guid}", DeleteAsync);
        api.MapGet("/api-keys/{id:guid}/usage", UsageAsync);
    }

    /// <summary>The most uses a limit may allow.</summary>
    public const int MaxLimit = 100_000_000;

    private static ApiKeyDto ToDto(ApiKey key, TimeProvider timeProvider) => new(
        key.Id,
        key.Name,
        key.Description,
        ApiEndpoints.Utc(key.CreatedAt),
        ApiEndpoints.Utc(key.UpdatedAt),
        ApiEndpoints.Utc(key.ValueSetAt),
        key.Hosts,
        key.RequestsPerMinute,
        key.RequestsPerMonth,
        key.Month == timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) ? key.MonthUses : 0);

    private static async Task<Results<ValidationProblem, Ok<ApiKeyPageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "API keys") is { } problem)
        {
            return problem;
        }

        // Only the name and the description are searched: the value is never read to list keys.
        var (items, total, served, size) = await ListPaging.PageAsync(
            db.ApiKeys,
            search,
            key => [key.Name, key.Description],
            rows => rows.OrderBy(key => key.Name, StringComparer.OrdinalIgnoreCase).ThenBy(key => key.Id),
            page,
            pageSize,
            cancellationToken);
        return TypedResults.Ok(new ApiKeyPageDto([.. items.Select(key => ToDto(key, timeProvider))], total, served, size));
    }

    private static async Task<Results<NotFound, Ok<ApiKeyDto>>> GetAsync(Guid id, NeuRailDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(key => key.Id == id, cancellationToken) is { } key
            ? TypedResults.Ok(ToDto(key, timeProvider))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<ApiKeyDto>>> CreateAsync(
        ApiKeyCreateDto input, HttpContext context, NeuRailDbContext db, ApiKeyVault vault, AuditLog audit, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name))
        {
            errors["name"] = [ReferenceNames.Rule];
        }
        else if (await db.ApiKeys.AnyAsync(row => row.Name == input.Name, cancellationToken))
        {
            // The column compares without case, so this finds OpenAIKey for openaikey too.
            errors["name"] = [NameInUse(input.Name)];
        }

        await ApiEndpoints.CheckCapAsync(db.ApiKeys, MaxPerWorkspace, "API keys", errors, cancellationToken);
        CheckDescription(input.Description, errors);
        CheckValue(input.Value, errors);
        var hosts = CheckHostsAndLimits(input.Hosts, input.RequestsPerMinute, input.RequestsPerMonth, errors);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var key = new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = input.Name,
            Description = ApiEndpoints.Optional(input.Description),
            ProtectedValue = vault.Protect(input.Value),
            CreatedAt = now,
            UpdatedAt = now,
            ValueSetAt = now,
            Hosts = ApiKeyHosts.Write(hosts),
            RequestsPerMinute = input.RequestsPerMinute,
            RequestsPerMonth = input.RequestsPerMonth,
        };
        db.ApiKeys.Add(key);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.ApiKeyCreated, key, context, db, audit, cancellationToken), NameInUse(input.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/api-keys/{key.Id}", ToDto(key, timeProvider));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<ApiKeyDto>>> UpdateAsync(
        Guid id, ApiKeyUpdateDto input, HttpContext context, NeuRailDbContext db, ApiKeyVault vault, AuditLog audit, TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var key = await db.ApiKeys.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (key is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        CheckDescription(input.Description, errors);
        if (input.Value is not null)
        {
            CheckValue(input.Value, errors);
        }

        var hosts = CheckHostsAndLimits(input.Hosts, input.RequestsPerMinute, input.RequestsPerMonth, errors);

        // The binding (R10.3): a stored secret is never sent to a host it wasn't entered for. Whoever adds a host must
        // know the secret, so editing the list alone can't point someone else's key at another server.
        var bound = ApiKeyHosts.Read(key.Hosts);
        if (input.Value is null && !errors.ContainsKey("hosts") && hosts.FirstOrDefault(host => !ApiKeyHosts.Allows(bound, host)) is { } added)
        {
            errors["value"] = [$"Type the secret again to add {added}: a stored secret is never sent to a host it wasn't entered for."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        key.Description = ApiEndpoints.Optional(input.Description);
        if (input.Value is not null)
        {
            key.ProtectedValue = vault.Protect(input.Value);
            key.ValueSetAt = now;
        }

        key.Hosts = ApiKeyHosts.Write(hosts);
        key.RequestsPerMinute = input.RequestsPerMinute;
        key.RequestsPerMonth = input.RequestsPerMonth;
        key.UpdatedAt = now;
        await AuditAsync(AuditEventTypes.ApiKeyUpdated, key, context, db, audit, cancellationToken);
        return TypedResults.Ok(ToDto(key, timeProvider));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var key = await db.ApiKeys.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (key is null)
        {
            return TypedResults.NotFound();
        }

        db.ApiKeys.Remove(key);
        await AuditAsync(AuditEventTypes.ApiKeyDeleted, key, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The projects whose saved workflows refer to the key in any text, for the delete confirmation (section K).
    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var key = await db.ApiKeys.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (key is null)
        {
            return TypedResults.NotFound();
        }

        // An assistant that names the credential stops working with it, like a workflow that writes $api:Name.
        var assistants = await db.Assistants.AsNoTracking().Where(row => row.CredentialName == key.Name).OrderBy(row => row.Name).Select(row => row.Name).ToListAsync(cancellationToken);
        return TypedResults.Ok(new UsageDto(await ReferenceUsage.ProjectsAsync(db, ReferenceSyntax.ApiKey, key.Name, cancellationToken), assistants));
    }

    // The audit log saves the change with its entry: the subject is the key's name, never its value.
    private static Task AuditAsync(string type, ApiKey key, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, key.Name), cancellationToken);
    }

    private static string NameInUse(string name) => $"An API key named \"{name}\" already exists.";

    // The hosts the key may go to (at least one; the owner, 2026-12-11) and its limits (R1.51, DEC-047).
    private static IReadOnlyList<string> CheckHostsAndLimits(string? hosts, int? perMinute, int? perMonth, Dictionary<string, string[]> errors)
    {
        if (!ApiKeyHosts.TryParse(hosts, out var parsed, out var problem))
        {
            errors["hosts"] = [problem!];
        }
        else if (parsed.Count == 0)
        {
            errors["hosts"] = ["Add at least one host the key may go to, such as api.openai.com; a key without hosts isn't sent anywhere."];
        }

        if (perMinute is < 1 or > MaxLimit)
        {
            errors["requestsPerMinute"] = ["Allow at least 1 use a minute, or leave it empty for no limit."];
        }

        if (perMonth is < 1 or > MaxLimit)
        {
            errors["requestsPerMonth"] = ["Allow at least 1 use a month, or leave it empty for no limit."];
        }

        return parsed;
    }

    private static void CheckDescription(string? description, Dictionary<string, string[]> errors)
    {
        var text = ApiEndpoints.Optional(description);
        if (text?.Length > ApiKey.MaxDescriptionLength)
        {
            errors["description"] = [$"Keep the description to {ApiKey.MaxDescriptionLength} characters."];
        }
        else if (text?.Any(char.IsControl) == true)
        {
            errors["description"] = ["Keep the description on one line, without control characters."];
        }
    }

    // The messages never repeat the value. Line breaks and tabs are allowed (PEM keys, JSON), other control characters
    // are not: no secret needs them, and they are how header injection starts.
    private static void CheckValue(string? value, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors["value"] = ["Type the key's value."];
        }
        else if (value.Length > ApiKey.MaxValueLength)
        {
            errors["value"] = [$"Keep the value to {ApiKey.MaxValueLength} characters."];
        }
        else if (value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            errors["value"] = ["The value can have line breaks and tabs, but no other control characters."];
        }
    }
}
