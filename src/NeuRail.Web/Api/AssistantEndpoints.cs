using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Roles;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Assistants;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace NeuRail.Web.Api;

/// <summary>
/// Assistants of the current workspace: <c>/api/v1/assistants</c> (R1.36, R10.2, DEC-171). An assistant is the AI: a
/// provider, where it is, the models it offers and the name of its credential. It holds no secret, so every field can
/// be shown. A save is refused when the credential's secret may not go to the assistant's address (R10.3); Test sends a
/// short prompt through it and shows the reply.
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
        api.MapPost("/assistants/models", ModelsAsync).RequireRateLimiting(RateLimits.CredentialTest);
    }

    private static AssistantDto ToDto(Assistant row, CredentialKindRegistry kinds) => new(
        row.Id,
        row.Name,
        row.Description,
        row.Provider,
        ModelConnections.ReadSettings(row),
        row.CredentialName,
        ModelConnections.ReadModels(row),
        ModelConnections.IsLocal(row, kinds),
        row.Role,
        AssistantProvider.ReadDials(row.RoleDials),
        row.SystemPrompt,
        row.Temperature,
        row.MaxOutputTokens,
        ApiEndpoints.Utc(row.CreatedAt),
        ApiEndpoints.Utc(row.UpdatedAt));

    private static async Task<Results<ValidationProblem, Ok<AssistantPageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, CredentialKindRegistry kinds, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "assistants") is { } problem)
        {
            return problem;
        }

        var (items, total, served, size) = await ListPaging.PageAsync(
            db.Assistants,
            search,
            row => [row.Name, row.Description, kinds.Find(row.Provider)?.Name, row.Models ?? row.Model, row.CredentialName, RoleCatalog.Find(row.Role)?.Name],
            rows => rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Id),
            page,
            pageSize,
            cancellationToken);
        return TypedResults.Ok(new AssistantPageDto([.. items.Select(row => ToDto(row, kinds))], total, served, size));
    }

    private static async Task<Results<NotFound, Ok<AssistantDto>>> GetAsync(Guid id, NeuRailDbContext db, CredentialKindRegistry kinds, CancellationToken cancellationToken) =>
        await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken) is { } row
            ? TypedResults.Ok(ToDto(row, kinds))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<AssistantDto>>> CreateAsync(
        AssistantInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CredentialKindRegistry kinds,
        ModelConnections connections, CancellationToken cancellationToken)
    {
        var (errors, checkedRow) = await CheckAsync(input, null, db, kinds, connections, cancellationToken);
        await ApiEndpoints.CheckCapAsync(db.Assistants, MaxPerWorkspace, "assistants", errors, cancellationToken);
        if (errors.Count > 0 || checkedRow is null)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var row = new Assistant { Id = Guid.NewGuid(), Name = input.Name.Trim(), Model = string.Empty, CreatedAt = now };
        Apply(row, checkedRow, input, now);
        db.Assistants.Add(row);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.AssistantCreated, row, context, db, audit, cancellationToken), NameInUse(row.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/assistants/{row.Id}", ToDto(row, kinds));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<AssistantDto>>> UpdateAsync(
        Guid id, AssistantInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CredentialKindRegistry kinds,
        ModelConnections connections, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var (errors, checkedRow) = await CheckAsync(input, id, db, kinds, connections, cancellationToken);
        if (errors.Count > 0 || checkedRow is null)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        row.Name = input.Name.Trim();
        Apply(row, checkedRow, input, timeProvider.GetUtcNow().UtcDateTime);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.AssistantUpdated, row, context, db, audit, cancellationToken), NameInUse(row.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Ok(ToDto(row, kinds));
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

    // The projects whose workflows pick the assistant, as a saved setup or as a widget's connection, or whose
    // Configuration makes it the default, for the delete confirmation.
    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(
        Guid id, NeuRailDbContext db, Core.Catalog.IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        // A workflow stored before agents (DEC-172) names the assistant in the widget, under these ids, until it is saved
        // again. Its widget may be one that is gone since (LLM Chat, Ask Agent: DEC-173), so a type the catalog doesn't
        // know is read under the same ids.
        string[] legacy = ["assistant", "credential", "judge"];
        var properties = catalog.Descriptors.ToDictionary(
            descriptor => descriptor.TypeId,
            descriptor => descriptor.Properties.Where(property => property.Editor is Editors.Assistant or Editors.Credential).Select(property => property.Id)
                .Concat(legacy.Where(id => descriptor.Properties.All(property => property.Id != id || property.Editor == Editors.Agent))).Distinct(StringComparer.Ordinal).ToList(),
            StringComparer.Ordinal);
        var workflows = await db.Workflows.AsNoTracking().Select(workflow => new { workflow.ProjectId, workflow.Document }).ToListAsync(cancellationToken);
        var projectIds = workflows.Where(workflow => Picks(workflow.Document, properties, legacy, row.Name)).Select(workflow => workflow.ProjectId).ToHashSet();
        var projects = await db.Projects.AsNoTracking().Select(project => new { project.Id, project.Name, project.Configuration }).ToListAsync(cancellationToken);
        var names = projects
            .Select(project => new { project.Id, project.Name, Configuration = ProjectConfigurations.Read(project.Configuration) })
            .Where(project => projectIds.Contains(project.Id)
                || string.Equals(project.Configuration?.DefaultAssistant, row.Name, StringComparison.OrdinalIgnoreCase)
                || project.Configuration?.Agents?.Any(agent => string.Equals(agent.Assistant?.Trim(), row.Name, StringComparison.OrdinalIgnoreCase)) == true)
            .Select(project => project.Name)
            .Order(StringComparer.OrdinalIgnoreCase);
        return TypedResults.Ok(new UsageDto([.. names]));
    }

    private static bool Picks(string document, Dictionary<string, List<string>> properties, string[] legacy, string name)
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
                && widget["properties"] is JsonObject values
                && (properties.TryGetValue(type, out var ids) ? ids : [.. legacy]).Any(id => values[id] is JsonValue value
                    && value.GetValueKind() == JsonValueKind.String
                    && string.Equals(value.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return true; // an unreadable document counts as using it, so a delete warning is never skipped
        }
    }

    private static async Task<Results<NotFound, Ok<AssistantTestDto>>> TestAsync(
        Guid id, NeuRailDbContext db, IChatClientProvider chats, CredentialKindRegistry kinds, CancellationToken cancellationToken)
    {
        var row = await db.Assistants.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        var settings = AssistantProvider.Settings(row);
        if (settings.Model.Length == 0 && kinds.Find(row.Provider) is not { NeedsModel: false })
        {
            return TypedResults.Ok(new AssistantTestDto(false, $"\"{row.Name}\" lists no model to test.", "Edit the assistant and add a model.", null));
        }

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
            var options = new ChatOptions { ModelId = settings.Model.Length == 0 ? null : settings.Model, Temperature = (float?)settings.Temperature, MaxOutputTokens = settings.MaxOutputTokens };
            var reply = (await chat.GetResponseAsync(messages, options, timeout.Token)).Text ?? string.Empty;
            return TypedResults.Ok(new AssistantTestDto(
                true, settings.Model.Length == 0 ? $"\"{row.Name}\" answered." : $"{settings.Model} answered through \"{row.Name}\".", null, reply.Length > MaxTestReply ? reply[..MaxTestReply] + "…" : reply));
        }
        catch (WidgetException exception)
        {
            return TypedResults.Ok(new AssistantTestDto(false, exception.Message, exception.Recommendation, null));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TypedResults.Ok(new AssistantTestDto(false, $"\"{row.Name}\" didn't answer within 60 seconds.", "Try a smaller model, or check that the server is up.", null));
        }
    }

    // The models a provider offers, for the form: asked through the same checks as every open, so the secret of the
    // credential goes only to a host it is bound to. Nothing is saved.
    private static async Task<Results<ValidationProblem, Ok<AssistantModelsDto>>> ModelsAsync(
        AssistantModelsInputDto input, CredentialKindRegistry kinds, ModelConnections connections, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        // The name is only said back in a message: one that couldn't be saved isn't.
        var name = input.Name?.Trim() is { Length: > 0 and <= Assistant.MaxNameLength } given && !given.Any(char.IsControl) ? given : "new";
        var candidate = Candidate(name, input.Provider, input.Settings, input.Credential, kinds, errors);
        if (candidate is null)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var (listed, problem) = await connections.ListModelsAsync(candidate, cancellationToken);

        // The names come from someone else's server: only ones an assistant could save are passed on.
        var models = listed.Where(model => model is { Length: > 0 and <= Assistant.MaxModelLength } && !model.Any(char.IsControl)).Take(Assistant.MaxModels).ToList();
        return TypedResults.Ok(problem is not null
            ? new AssistantModelsDto(false, [], problem.Message, problem.Advice)
            : models.Count == 0
                ? new AssistantModelsDto(true, [], $"{kinds.Find(candidate.Provider)!.Name} didn't list any models.", "Type their names.")
                : new AssistantModelsDto(true, models, null, null));
    }

    private static void Apply(Assistant row, Assistant checkedRow, AssistantInputDto input, DateTime now)
    {
        row.Description = ApiEndpoints.Optional(input.Description);
        row.Provider = checkedRow.Provider;
        row.Settings = checkedRow.Settings;
        row.Models = checkedRow.Models;
        row.Model = checkedRow.Model;
        row.CredentialName = checkedRow.CredentialName;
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

    // The provider, its settings and the credential of an assistant as a form holds them, as a row that isn't saved; or
    // null with the errors. A secret is never among the settings: it is a credential of the vault.
    private static Assistant? Candidate(
        string? name, string? provider, IReadOnlyDictionary<string, string>? settings, string? credential, CredentialKindRegistry kinds, Dictionary<string, string[]> errors)
    {
        if (kinds.Find(provider ?? string.Empty) is not { IsAssistant: true } kind)
        {
            errors["provider"] = ["Pick the assistant's provider."];
            return null;
        }

        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, value) in settings ?? new Dictionary<string, string>())
        {
            if (kind.Fields.FirstOrDefault(field => field.Id == id) is not { } field)
            {
                errors[id.Length > 40 ? "settings" : id] = [$"{kind.Name} has no setting of that name."];
            }
            else if (field.Secret)
            {
                errors[id] = [$"\"{field.Label}\" isn't typed here: add it under Credentials, and pick it as the assistant's credential."];
            }
            else if (value?.Length > CredentialService.MaxValueLength || value?.Any(char.IsControl) == true)
            {
                errors[id] = [$"Keep \"{field.Label}\" to {CredentialService.MaxValueLength} characters on one line."];
            }
            else if (!string.IsNullOrWhiteSpace(value))
            {
                kept[id] = value.Trim();
            }
        }

        var named = ApiEndpoints.Optional(credential);
        if (named is not null && !Core.References.ReferenceNames.IsValid(named))
        {
            errors[ModelConnections.CredentialField] = ["This workspace has no credential of that name."];
        }

        return errors.Count > 0
            ? null
            : new Assistant
            {
                Name = ApiEndpoints.Optional(name) ?? "This assistant",
                Provider = kind.Id,
                Settings = JsonSerializer.Serialize(kept),
                CredentialName = named,
                Model = string.Empty,
            };
    }

    private static async Task<(Dictionary<string, string[]> Errors, Assistant? Row)> CheckAsync(
        AssistantInputDto input, Guid? id, NeuRailDbContext db, CredentialKindRegistry kinds, ModelConnections connections, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > Assistant.MaxNameLength || name.Any(char.IsControl))
        {
            errors["name"] = [$"Give the assistant a name of 1 to {Assistant.MaxNameLength} characters on one line."];
        }
        else if ((await db.Assistants.AsNoTracking().Where(row => row.Id != id).Select(row => row.Name).ToListAsync(cancellationToken)).Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            // Compared here and not by the database, which tells É from é: the checks before a run don't.
            errors["name"] = [NameInUse(name)];
        }

        if (ApiEndpoints.Optional(input.Description) is { } description
            && (description.Length > Assistant.MaxDescriptionLength || description.Any(char.IsControl)))
        {
            errors["description"] = [$"Keep the description to {Assistant.MaxDescriptionLength} characters on one line."];
        }

        var models = (input.Models ?? []).Select(model => model?.Trim() ?? string.Empty).Where(model => model.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (models.Count > Assistant.MaxModels)
        {
            errors[ModelConnections.ModelsField] = [$"List at most {Assistant.MaxModels} models."];
        }
        else if (models.Any(model => model.Length > Assistant.MaxModelLength || model.Any(char.IsControl)))
        {
            errors[ModelConnections.ModelsField] = [$"Keep each model's name to {Assistant.MaxModelLength} characters on one line, such as llama3.2."];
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

        // The checks of every open, made on the save too (R10.3): the provider's own rules, and that the credential's
        // secret may go to this address.
        var candidate = Candidate(name, input.Provider, input.Settings, input.Credential, kinds, errors);
        if (candidate is null)
        {
            return (errors, null);
        }

        candidate.Models = models.Count == 0 ? null : JsonSerializer.Serialize(models);
        candidate.Model = models.FirstOrDefault() ?? string.Empty;

        // As they are stored, with letters outside ASCII written out: the database doesn't hold the column to its length.
        if (candidate.Models?.Length > Assistant.MaxJsonLength)
        {
            errors[ModelConnections.ModelsField] = ["The models' names are too long together. List fewer, or shorter ones."];
        }

        if (candidate.Settings.Length > Assistant.MaxJsonLength)
        {
            errors["settings"] = ["The provider's settings are too long together."];
        }
        if (await connections.CheckAsync(candidate, cancellationToken) is { } problem)
        {
            errors[problem.Field] = [problem.Field == ModelConnections.CredentialField ? $"{problem.Message} {problem.Advice}" : problem.Message];
        }

        return (errors, candidate);
    }

    private static Task AuditAsync(string type, Assistant row, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, row.Name), cancellationToken);
    }

    private static string NameInUse(string name) => $"An assistant named \"{name}\" already exists.";
}
