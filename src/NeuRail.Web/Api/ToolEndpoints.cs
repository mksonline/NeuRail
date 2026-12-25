using NeuRail.Core.Catalog;
using NeuRail.Core.References;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DataLanguage = NeuRail.Infrastructure.Data.ToolLanguage;
using DtoLanguage = NeuRail.Web.Client.Api.ToolLanguage;

namespace NeuRail.Web.Api;

/// <summary>
/// Tools of the current workspace: <c>/api/v1/tools</c> (R1.37, Q14, DEC-033). Every member lists and reads them,
/// because a project confirms a tool after reading its script; only the administrator adds, changes, deletes or
/// test-runs one. A project's confirmations: <c>/api/v1/projects/{id}/tool-confirmations</c>.
/// </summary>
internal static class ToolEndpoints
{
    /// <summary>The most tools a workspace may have.</summary>
    public const int MaxPerWorkspace = 100;

    private const string ProblemTitle = "The tool has problems.";

    /// <summary>Maps the tool endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapToolEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/tools", ListAsync);
        api.MapGet("/tools/status", StatusAsync);
        api.MapGet("/tools/{id:guid}", GetAsync);
        api.MapGet("/tools/{id:guid}/usage", UsageAsync);
        api.MapPost("/tools", CreateAsync).RequireAuthorization(WorkspaceClaimsPrincipalFactory.AdministratorPolicy);
        api.MapPut("/tools/{id:guid}", UpdateAsync).RequireAuthorization(WorkspaceClaimsPrincipalFactory.AdministratorPolicy);
        api.MapDelete("/tools/{id:guid}", DeleteAsync).RequireAuthorization(WorkspaceClaimsPrincipalFactory.AdministratorPolicy);
        api.MapPost("/tools/{id:guid}/test", TestAsync)
            .RequireAuthorization(WorkspaceClaimsPrincipalFactory.AdministratorPolicy)
            .RequireRateLimiting(RateLimits.Runs);
        api.MapPost("/projects/{id:guid}/tool-confirmations/pending", PendingAsync);
        api.MapPost("/projects/{id:guid}/tool-confirmations", ConfirmAsync);
    }

    /// <summary>The tool as the API shows it.</summary>
    /// <param name="tool">The tool.</param>
    /// <returns>The DTO.</returns>
    public static ToolDto ToDto(Tool tool) => new(
        tool.Id,
        tool.Name,
        tool.Description,
        (DtoLanguage)(int)tool.Language,
        tool.Script,
        [.. ToolDeclarations.ReadPorts(tool.Inputs).Select(port => new ToolPortDto(port.Name, port.Description))],
        [.. ToolDeclarations.ReadPorts(tool.Outputs).Select(port => new ToolPortDto(port.Name, port.Description))],
        ToolDeclarations.ReadEnvironment(tool.Environment),
        tool.TimeoutSeconds,
        tool.AllowNetwork,
        tool.ScriptHash,
        ApiEndpoints.Utc(tool.CreatedAt),
        ApiEndpoints.Utc(tool.UpdatedAt),
        tool.OnlyReads);

    /// <summary>Whether tools can run, for the Tools page and the Environment page.</summary>
    /// <param name="context">The request, for the caller's administrator claim.</param>
    /// <param name="environment">The detector.</param>
    /// <param name="options">The tool settings.</param>
    /// <param name="cancellationToken">Cancels the detection.</param>
    /// <returns>The status.</returns>
    public static async Task<ToolsStatusDto> StatusOfAsync(HttpContext context, EnvironmentDetector environment, ToolOptions options, CancellationToken cancellationToken)
    {
        var found = await environment.DetectAsync(false, cancellationToken);
        string? Version(string id) => found.FirstOrDefault(status => status.Component.Id == id && status.Found)?.Version;
        return new ToolsStatusDto(
            options.Enabled,
            found.Any(status => status.Component.Id == EnvironmentDetector.NetworkIsolation && status.Found),
            options.AllowWithoutNetworkIsolation,
            context.User.HasClaim(WorkspaceClaimsPrincipalFactory.AdministratorClaim, "true"),
            Version(EnvironmentDetector.Python),
            Version(EnvironmentDetector.PowerShell));
    }

    private static async Task<Ok<ToolsStatusDto>> StatusAsync(HttpContext context, EnvironmentDetector environment, IOptions<ToolOptions> options, CancellationToken cancellationToken) =>
        TypedResults.Ok(await StatusOfAsync(context, environment, options.Value, cancellationToken));

    private static async Task<Ok<List<ToolDto>>> ListAsync(NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var tools = await db.Tools.AsNoTracking().ToListAsync(cancellationToken);
        return TypedResults.Ok(tools.OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).Select(ToDto).ToList());
    }

    private static async Task<Results<NotFound, Ok<ToolDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken) =>
        await db.Tools.AsNoTracking().FirstOrDefaultAsync(tool => tool.Id == id, cancellationToken) is { } tool ? TypedResults.Ok(ToDto(tool)) : TypedResults.NotFound();

    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, IWidgetCatalog catalog, CancellationToken cancellationToken)
    {
        var tool = await db.Tools.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (tool is null)
        {
            return TypedResults.NotFound();
        }

        var projects = (await WorkspaceWorkflows.WidgetsAsync(db, catalog, cancellationToken))
            .Where(widget => widget.Tools.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            .Select(widget => widget.Project)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return TypedResults.Ok(new UsageDto(projects));
    }

    private static async Task<Results<ValidationProblem, Created<ToolDto>>> CreateAsync(
        ToolInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var errors = Check(input);
        if (!errors.ContainsKey("name") && await db.Tools.AnyAsync(row => row.Name == input.Name, cancellationToken))
        {
            errors["name"] = [NameInUse(input.Name)];
        }

        await ApiEndpoints.CheckCapAsync(db.Tools, MaxPerWorkspace, "tools", errors, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var tool = new Tool { Id = Guid.NewGuid(), Name = input.Name, CreatedAt = now };
        Apply(tool, input, now);
        db.Tools.Add(tool);
        if (await UniqueNames.SaveAsync(() => AuditAsync(AuditEventTypes.ToolCreated, tool, context, db, audit, cancellationToken), NameInUse(input.Name), ProblemTitle) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/tools/{tool.Id}", ToDto(tool));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<ToolDto>>> UpdateAsync(
        Guid id, ToolInputDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var tool = await db.Tools.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (tool is null)
        {
            return TypedResults.NotFound();
        }

        var errors = Check(input with { Name = tool.Name });
        if (!string.Equals(input.Name, tool.Name, StringComparison.Ordinal))
        {
            errors["name"] = ["A tool's name can't change: workflows refer to it. Add a new tool instead."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: ProblemTitle);
        }

        Apply(tool, input, timeProvider.GetUtcNow().UtcDateTime);
        await AuditAsync(AuditEventTypes.ToolUpdated, tool, context, db, audit, cancellationToken);
        return TypedResults.Ok(ToDto(tool));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var tool = await db.Tools.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (tool is null)
        {
            return TypedResults.NotFound();
        }

        db.Tools.Remove(tool);
        await AuditAsync(AuditEventTypes.ToolDeleted, tool, context, db, audit, cancellationToken);
        return TypedResults.NoContent();
    }

    // The administrator's Test run: the tool as it is saved, under every safeguard but the project confirmation.
    private static async Task<Results<NotFound, ValidationProblem, Ok<ToolTestResultDto>>> TestAsync(
        Guid id, ToolTestDto input, NeuRailDbContext db, ToolRunGate gate, IToolRunner runner, CancellationToken cancellationToken)
    {
        var tool = await db.Tools.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (tool is null)
        {
            return TypedResults.NotFound();
        }

        var inputs = input.Inputs ?? new Dictionary<string, string>();
        if (inputs.Count > ToolDeclarations.MaxPorts || inputs.Sum(pair => (long)pair.Key.Length + (pair.Value?.Length ?? 0)) > Tool.MaxScriptLength)
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["inputs"] = [$"Keep the sample input to {ToolDeclarations.MaxPorts} values and {Tool.MaxScriptLength:N0} characters."] },
                title: "The test can't run.");
        }

        gate.Allow(tool.Id, ToolDeclarations.Hash(tool));
        var run = new RunInfo("test-" + Guid.NewGuid().ToString("N"), tool.WorkspaceId.ToString(), "tools-page");
        var result = await runner.RunAsync(
            new ToolRunRequest(new ToolRef(tool.Name), inputs.ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase), run),
            cancellationToken);
        return TypedResults.Ok(new ToolTestResultDto(result.Succeeded, result.Outputs, result.Message, result.Recommendation));
    }

    // The tools a workflow names that its project hasn't confirmed as they are now, for the confirmation dialog.
    private static async Task<Results<NotFound, ValidationProblem, Ok<List<ToolDto>>>> PendingAsync(
        Guid id, ToolPendingDto input, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var names = (input.Names ?? []).Where(ReferenceNames.IsValid).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count > MaxPerWorkspace)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["names"] = [$"Send at most {MaxPerWorkspace} names."] });
        }

        var tools = await db.Tools.AsNoTracking().Where(tool => names.Contains(tool.Name)).ToListAsync(cancellationToken);
        var confirmed = await db.ToolConfirmations.AsNoTracking().Where(row => row.ProjectId == id).Select(row => new { row.ToolId, row.ScriptHash }).ToListAsync(cancellationToken);
        return TypedResults.Ok(tools
            .Where(tool => !confirmed.Any(row => row.ToolId == tool.Id && row.ScriptHash == tool.ScriptHash))
            .OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToDto)
            .ToList());
    }

    private static async Task<Results<NotFound, ValidationProblem, NoContent>> ConfirmAsync(
        Guid id, ToolConfirmationDto input, HttpContext context, NeuRailDbContext db, AuditLog audit, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var items = input.Tools ?? [];
        if (items.Count is 0 or > MaxPerWorkspace)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["tools"] = [$"Confirm 1 to {MaxPerWorkspace} tools."] }, title: "The confirmation has problems.");
        }

        var ids = items.Select(item => item.ToolId).Distinct().ToList();
        var tools = await db.Tools.AsNoTracking().Where(tool => ids.Contains(tool.Id)).ToListAsync(cancellationToken);
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < items.Count; i++)
        {
            var tool = tools.FirstOrDefault(row => row.Id == items[i].ToolId);
            if (tool is null)
            {
                errors[$"tools[{i}].toolId"] = ["This workspace has no such tool."];
            }
            else if (!string.Equals(tool.ScriptHash, items[i].ScriptHash, StringComparison.Ordinal))
            {
                errors[$"tools[{i}].scriptHash"] = [$"The tool {tool.Name} changed since you read it. Read it again, then confirm."];
            }
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors, title: "The confirmation has problems.");
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var actor = ApiEndpoints.Actor(context);
        var existing = await db.ToolConfirmations.AsNoTracking().Where(row => row.ProjectId == id && ids.Contains(row.ToolId)).ToListAsync(cancellationToken);
        var added = tools.Where(tool => !existing.Any(row => row.ToolId == tool.Id && row.ScriptHash == tool.ScriptHash)).ToList();
        if (added.Count == 0)
        {
            return TypedResults.NoContent();
        }

        db.ToolConfirmations.AddRange(added.Select(tool => new ToolConfirmation { Id = Guid.NewGuid(), ProjectId = id, ToolId = tool.Id, ScriptHash = tool.ScriptHash, ConfirmedAt = now }));
        try
        {
            // The audit entry saves the confirmations with it.
            await audit.WriteAsync(
                new AuditEntry(
                    AuditEventTypes.ToolConfirmed,
                    actor.UserId,
                    db.CurrentWorkspaceId,
                    $"project {id}: {string.Join(", ", added.Select(tool => $"{tool.Name} ({tool.ScriptHash[..Math.Min(12, tool.ScriptHash.Length)]})"))}"),
                cancellationToken);
        }
        catch (DbUpdateException exception) when (Infrastructure.Data.DbErrors.IsUniqueViolation(exception))
        {
            // Two confirmations at once: the other one was saved, which is all that's needed.
        }

        return TypedResults.NoContent();
    }

    private static void Apply(Tool tool, ToolInputDto input, DateTime now)
    {
        tool.Description = ApiEndpoints.Optional(input.Description);
        tool.Language = (DataLanguage)(int)input.Language;
        tool.Script = input.Script.Replace("\r\n", "\n", StringComparison.Ordinal);
        tool.Inputs = ToolDeclarations.Write(Ports(input.Inputs));
        tool.Outputs = ToolDeclarations.Write(Ports(input.Outputs));
        tool.Environment = ToolDeclarations.Write(input.Environment ?? new Dictionary<string, string>());
        tool.TimeoutSeconds = input.TimeoutSeconds;
        tool.AllowNetwork = input.AllowNetwork;
        tool.OnlyReads = input.OnlyReads;
        tool.ScriptHash = ToolDeclarations.Hash(tool);
        tool.UpdatedAt = now;
    }

    private static IEnumerable<ToolPort> Ports(IReadOnlyList<ToolPortDto>? ports) =>
        (ports ?? []).Select(port => new ToolPort(port.Name.Trim(), ApiEndpoints.Optional(port.Description)));

    private static Dictionary<string, string[]> Check(ToolInputDto input)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name))
        {
            errors["name"] = [ReferenceNames.Rule];
        }

        if (ApiEndpoints.Optional(input.Description) is { } description && (description.Length > Tool.MaxDescriptionLength || description.Any(char.IsControl)))
        {
            errors["description"] = [$"Keep the description to {Tool.MaxDescriptionLength} characters on one line."];
        }

        if (!Enum.IsDefined(input.Language))
        {
            errors["language"] = ["Choose PowerShell or Python."];
        }

        if (string.IsNullOrWhiteSpace(input.Script))
        {
            errors["script"] = ["Write the script."];
        }
        else if (input.Script.Length > Tool.MaxScriptLength)
        {
            errors["script"] = [$"Keep the script to {Tool.MaxScriptLength:N0} characters."];
        }
        else if (input.Script.Contains('\0', StringComparison.Ordinal))
        {
            errors["script"] = ["The script can't contain a null character."];
        }

        var inputs = Ports(input.Inputs).ToList();
        var outputs = Ports(input.Outputs).ToList();
        if (ToolDeclarations.CheckPorts(inputs, "input") is { } inputProblem)
        {
            errors["inputs"] = [inputProblem];
        }

        if (ToolDeclarations.CheckPorts(outputs, "output") is { } outputProblem)
        {
            errors["outputs"] = [outputProblem];
        }

        if (ToolDeclarations.CheckEnvironment(input.Environment) is { } environmentProblem)
        {
            errors["environment"] = [environmentProblem];
        }

        if (ToolDeclarations.Write(inputs).Length > Tool.MaxDeclarationLength || ToolDeclarations.Write(outputs).Length > Tool.MaxDeclarationLength)
        {
            errors["inputs"] = ["The declarations are too long: shorten the descriptions."];
        }

        if (input.TimeoutSeconds is < 1 or > Tool.MaxTimeoutSeconds)
        {
            errors["timeoutSeconds"] = [$"Allow 1 to {Tool.MaxTimeoutSeconds} seconds."];
        }

        return errors;
    }

    private static string NameInUse(string name) => $"A tool named \"{name}\" already exists.";

    // The subject is the tool's name, id and hash, and whether it only reads; never its script.
    private static Task AuditAsync(string type, Tool tool, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var actor = ApiEndpoints.Actor(context);
        return audit.WriteAsync(new AuditEntry(type, actor.UserId, db.CurrentWorkspaceId, $"{tool.Name} ({tool.Id}, {tool.ScriptHash[..Math.Min(12, tool.ScriptHash.Length)]}{(tool.OnlyReads ? ", only reads" : string.Empty)})"), cancellationToken);
    }
}
