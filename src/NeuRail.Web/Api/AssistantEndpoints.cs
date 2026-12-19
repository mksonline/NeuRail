using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Roles;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Assistants;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace NeuRail.Web.Api;

/// <summary>
/// Assistants of the current workspace: <c>/api/v1/assistants</c> (R1.36, DEC-030). An assistant names a credential and
/// holds no secret, so every field can be shown; Test sends a short prompt through it and shows the reply.
/// </summary>
internal static class AssistantEndpoints
{
    /// <summary>The most assistants a workspace may have.</summary>
    public const int MaxPerWorkspace = 200;

    /// <summary>The prompt Test sends.</summary>
    public const string TestPrompt = "Say hello in one short sentence.";

    /// <summary>The longest reply Test shows.</summary>
    public const int MaxTestReply = 500;

    private const string ProblemTitle = "The assistant has problems.";

    /// <summary>Maps the assistant endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapAssistantEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/assistants", ListAsync);
        api.MapPost("/assistants", CreateAsync);
        api.MapGet("/assistants/{id:guid}", GetAsync);
        api.MapPut("/assistants/{id:guid}", UpdateAsync);
        api.MapDelete("/assistants/{id:guid}", DeleteAsync);
        api.MapGet("/assistants/{id:guid}/usage", UsageAsync);
        api.MapPost("/assistants/{id:guid}/test", TestAsync).RequireRateLimiting(RateLimits.CredentialTest);
    }

    private static AssistantDto ToDto(Assistant row) => new(
        row.Id,
        row.Name,
        row.Description,
        row.CredentialName,
        row.Model,
        row.Role,
        AssistantProvider.ReadDials(row.RoleDials),
        row.SystemPrompt,
        row.Temperature,
        row.MaxOutputTokens,
        ApiEndpoints.Utc(row.CreatedAt),
        ApiEndpoints.Utc(row.UpdatedAt));

    private static async Task<Results<ValidationProblem, Ok<AssistantPageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "assistants") is { } problem)
        {
            return problem;
        }

        var (items, total, served, size) = await ListPaging.PageAsync(
            db.Assistants,
            search,
            row => [row.Name, row.Description, row.Model, row.CredentialName, RoleCatalog.Find(row.Role)?.Name],
            rows => rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Id),
            page,
            pageSize,
            cancellationToken);
        return TypedResults.Ok(new AssistantPageDto([.. items.Select(ToDto)], total, served, size));
    }

    private static async Task<Results<NotFound, Ok<AssistantDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken) =>
        await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is { } row
            ? TypedResults.Ok(ToDto(row))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<AssistantDto>>> CreateAsync(
        AssistantInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var errors = await CheckAsync(input, null, db, cancellationToken);
        await ApiEndpoints.CheckCapAsync(db.Assistants, MaxPerWorkspace, "assistants", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new Assistant { Id = Guid.NewGuid(), Name = input.Name.Trim(), CredentialName = string.Empty, Model = string.Empty, CreatedAt = now };
        Apply(row, input, now);
        db.Assistants.Add(row);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.AssistantCreated, row, context, db, audit, cancellationToken), NameInUse(row.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/assistants/{row.Id}", ToDto(row));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<AssistantDto>>> UpdateAsync(
        Guid id, AssistantInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var errors = await CheckAsync(input, id, db, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        row.Name = input.Name.Trim();
        Apply(row, input, timeProvider.GetUtcNow().UtcDateTime);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.AssistantUpdated, row, context, db, audit, cancellationToken), NameInUse(row.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Ok(ToDto(row));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        db.Assistants.Remove(row);
        await AuditAsync(AuditEventTypes.AssistantDeleted, row, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The projects whose workflows pick the assistant, or whose Configuration makes it the default, for the delete confirmation.
    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(
        Guid id, NeuRailDbContext db, Core.Catalog.IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var properties = catalog.Descriptors.ToDictionary(
            descriptor => descriptor.TypeId,
            descriptor => descriptor.Properties.Where(property => property.Editor == Editors.Assistant).Select(property => property.Id).ToList(),
            StringComparer.Ordinal);
        var workflows = await db.Workflows.AsNoTracking().Select(workflow => new { workflow.ProjectId, workflow.Document }).ToListAsync(cancellationToken);
        var projectIds = workflows.Where(workflow => Picks(workflow.Document, properties, row.Name)).Select(workflow => workflow.ProjectId).ToHashSet();
        var projects = await db.Projects.AsNoTracking().Select(project => new { project.Id, project.Name, project.Configuration }).ToListAsync(cancellationToken);
        var names = projects
            .Where(project => projectIds.Contains(project.Id)
                || string.Equals(ProjectConfigurations.Read(project.Configuration)?.DefaultAssistant, row.Name, StringComparison.OrdinalIgnoreCase))
            .Select(project => project.Name)
            .Order(StringComparer.OrdinalIgnoreCase);
        return TypedResults.Ok(new UsageDto([.. names]));
    }

    private static bool Picks(string document, Dictionary<string, List<string>> properties, string name)
    {
        if (!document.Contains(name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var widgets = JsonNode.Parse(document)?["widgets"] as JsonArray ?? [];
            return widgets.OfType<JsonObject>().Any(widget =>
                widget["type"]?.GetValue<string>() is { } type
                && properties.TryGetValue(type, out var ids)
                && widget["properties"] is JsonObject values
                && ids.Any(id => values[id] is JsonValue value
                    && value.GetValueKind() == JsonValueKind.String
                    && string.Equals(value.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return true; // an unreadable document counts as using it, so a delete warning is never skipped
        }
    }

    private static async Task<Results<NotFound, Ok<AssistantTestDto>>> TestAsync(
        Guid id, NeuRailDbContext db, IChatClientProvider chats, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var settings = AssistantProvider.Settings(row);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var chat = await chats.GetAsync(settings.Credential, timeout.Token);
            List<ChatMessage> messages = [];
            if (RoleCatalog.SystemPrompt(RoleCatalog.Find(settings.Role), settings.RoleDials, settings.SystemPrompt) is { } system)
            {
                messages.Add(new ChatMessage(ChatRole.System, system));
            }

            messages.Add(new ChatMessage(ChatRole.User, TestPrompt));
            var options = new ChatOptions { ModelId = settings.Model, Temperature = (float?)settings.Temperature, MaxOutputTokens = settings.MaxOutputTokens };
            var reply = (await chat.GetResponseAsync(messages, options, timeout.Token)).Text ?? string.Empty;
            return TypedResults.Ok(new AssistantTestDto(
                true, $"{row.Model} answered through {row.CredentialName}.", null, reply.Length > MaxTestReply ? reply[..MaxTestReply] + "…" : reply));
        }
        catch (WidgetException exception)
        {
            return TypedResults.Ok(new AssistantTestDto(false, exception.Message, exception.Recommendation, null));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TypedResults.Ok(new AssistantTestDto(false, $"{row.Model} didn't answer within 60 seconds.", "Try a smaller model, or check that the server is up.", null));
        }
    }

    private static void Apply(Assistant row, AssistantInputDto input, DateTime now)
    {
        row.Description = ApiEndpoints.Optional(input.Description);
        row.CredentialName = input.Credential.Trim();
        row.Model = input.Model.Trim();
        var role = RoleCatalog.Find(input.Role);
        row.Role = role?.Id;
        row.RoleDials = role is null
            ? null
            : JsonSerializer.Serialize(role.Dials.ToDictionary(dial => dial.Id, dial => dial.LevelFrom(input.RoleDials).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        row.SystemPrompt = ApiEndpoints.Optional(input.SystemPrompt);
        row.Temperature = input.Temperature;
        row.MaxOutputTokens = input.MaxOutputTokens;
        row.UpdatedAt = now;
    }

    private static async Task<Dictionary<string, string[]>> CheckAsync(AssistantInputDto input, Guid? id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > Assistant.MaxNameLength || name.Any(char.IsControl))
        {
            errors["name"] = [$"Give the assistant a name of 1 to {Assistant.MaxNameLength} characters on one line."];
        }
        else if (await db.Assistants.AnyAsync(row => row.Name == name && row.Id != id, cancellationToken))
        {
            errors["name"] = [NameInUse(name)];
        }

        if (ApiEndpoints.Optional(input.Description) is { } description
            && (description.Length > Assistant.MaxDescriptionLength || description.Any(char.IsControl)))
        {
            errors["description"] = [$"Keep the description to {Assistant.MaxDescriptionLength} characters on one line."];
        }

        var credential = input.Credential?.Trim() ?? string.Empty;
        if (credential.Length == 0)
        {
            errors["credential"] = ["Choose the credential the assistant talks through."];
        }
        else if (!await db.Credentials.AnyAsync(row => row.Name == credential, cancellationToken))
        {
            errors["credential"] = [$"This workspace has no credential named \"{credential}\"."];
        }

        var model = input.Model?.Trim() ?? string.Empty;
        if (model.Length is 0 or > Assistant.MaxModelLength || model.Any(char.IsControl))
        {
            errors["model"] = [$"Name the model, in at most {Assistant.MaxModelLength} characters, such as llama3.2."];
        }

        if (!string.IsNullOrWhiteSpace(input.Role) && RoleCatalog.Find(input.Role) is null)
        {
            errors["role"] = ["Pick one of the roles."];
        }

        if (input.RoleDials?.Count > 10 || input.RoleDials?.Any(pair => pair.Key.Length > 40 || pair.Value is not ("1" or "2" or "3" or "4" or "5")) == true)
        {
            errors["roleDials"] = ["Set each dial from 1 to 5."];
        }

        if (ApiEndpoints.Optional(input.SystemPrompt)?.Length > Assistant.MaxSystemPromptLength)
        {
            errors["systemPrompt"] = [$"Keep the system prompt to {Assistant.MaxSystemPromptLength} characters."];
        }

        if (input.Temperature is { } temperature && (double.IsNaN(temperature) || temperature is < 0 or > 2))
        {
            errors["temperature"] = ["Choose a temperature from 0 to 2, or leave it empty."];
        }

        if (input.MaxOutputTokens is < 1 or > 1_000_000)
        {
            errors["maxOutputTokens"] = ["Choose at least 1 token, or leave it empty."];
        }

        return errors;
    }

    private static Task AuditAsync(string type, Assistant row, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, row.Name, actor.IpAddress), cancellationToken);
    }

    private static string NameInUse(string name) => $"An assistant named \"{name}\" already exists.";
}
