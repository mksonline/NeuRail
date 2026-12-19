using NeuRail.Core.References;
using NeuRail.Core.Variables;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>Variables of the current workspace: <c>/api/v1/variables</c> (R1.38, owner decision Q18), listed a page at a time.</summary>
internal static class VariableEndpoints
{
    /// <summary>The most variables a workspace may have.</summary>
    public const int MaxPerWorkspace = 1000;

    /// <summary>Maps the variable endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapVariableEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/variables", ListAsync);
        api.MapPost("/variables", CreateAsync);
        api.MapGet("/variables/{id:guid}", GetAsync);
        api.MapPut("/variables/{id:guid}", UpdateAsync);
        api.MapDelete("/variables/{id:guid}", DeleteAsync);
        api.MapGet("/variables/{id:guid}/usage", UsageAsync);
    }

    private static VariableDto ToDto(Variable variable) => new(
        variable.Id,
        variable.Name,
        variable.IsRuntime ? VariableKind.Runtime : VariableKind.Static,
        variable.Value,
        variable.Value is null ? null : VariableTypes.Infer(variable.Value),
        ApiEndpoints.Utc(variable.CreatedAt),
        ApiEndpoints.Utc(variable.UpdatedAt));

    private static async Task<Results<ValidationProblem, Ok<VariablePageDto>>> ListAsync(
        string? search, int? page, int? pageSize, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (ListPaging.Validate(page, pageSize, "variables") is { } problem)
        {
            return problem;
        }

        var (items, total, served, size) = await ListPaging.PageAsync(
            db.Variables,
            search,
            variable => [variable.Name, variable.Value],
            rows => rows.OrderBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase).ThenBy(variable => variable.Id),
            page,
            pageSize,
            cancellationToken);
        return TypedResults.Ok(new VariablePageDto([.. items.Select(ToDto)], total, served, size));
    }

    private static async Task<Results<NotFound, Ok<VariableDto>>> GetAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken) =>
        await db.Variables.AsNoTracking().FirstOrDefaultAsync(variable => variable.Id == id, cancellationToken) is { } variable
            ? TypedResults.Ok(ToDto(variable))
            : TypedResults.NotFound();

    private static async Task<Results<ValidationProblem, Created<VariableDto>>> CreateAsync(
        VariableInputDto input, NeuRailDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (await ValidateAsync(input, null, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var variable = new Variable { Id = Guid.NewGuid(), Name = input.Name, CreatedAt = now };
        Apply(variable, input, now);
        db.Variables.Add(variable);
        if (await SaveAsync(db, input.Name, cancellationToken) is { } lost)
        {
            return lost;
        }

        return TypedResults.Created($"/api/v1/variables/{variable.Id}", ToDto(variable));
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<VariableDto>>> UpdateAsync(
        Guid id, VariableInputDto input, NeuRailDbContext db, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var variable = await db.Variables.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (variable is null)
        {
            return TypedResults.NotFound();
        }

        if (await ValidateAsync(input, id, db, cancellationToken) is { } problem)
        {
            return problem;
        }

        Apply(variable, input, timeProvider.GetUtcNow().UtcDateTime);
        if (await SaveAsync(db, input.Name, cancellationToken) is { } lost)
        {
            return lost;
        }

        return TypedResults.Ok(ToDto(variable));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, NeuRailDbContext db, AuditLog audit, CancellationToken cancellationToken)
    {
        var variable = await db.Variables.FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (variable is null)
        {
            return TypedResults.NotFound();
        }

        db.Variables.Remove(variable);
        var actor = ApiEndpoints.Actor(context);
        await audit.WriteAsync(new AuditEntry(AuditEventTypes.VariableDeleted, actor.UserId, db.CurrentWorkspaceId, variable.Name, actor.IpAddress), cancellationToken);
        return TypedResults.NoContent();
    }

    // The projects whose saved workflows refer to the variable in any text, for the delete confirmation (section K).
    private static async Task<Results<NotFound, Ok<UsageDto>>> UsageAsync(Guid id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var variable = await db.Variables.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, cancellationToken);
        return variable is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new UsageDto(await ReferenceUsage.ProjectsAsync(db, ReferenceSyntax.Variable, variable.Name, cancellationToken)));
    }

    private const string ProblemTitle = "The variable has problems.";

    private static string NameInUse(string name) => $"A variable named \"{name}\" already exists.";

    private static Task<ValidationProblem?> SaveAsync(NeuRailDbContext db, string name, CancellationToken cancellationToken) =>
        UniqueNames.SaveAsync(() => db.SaveChangesAsync(cancellationToken), NameInUse(name), ProblemTitle);

    private static void Apply(Variable variable, VariableInputDto input, DateTime now)
    {
        variable.Name = input.Name;
        variable.IsRuntime = input.Kind == VariableKind.Runtime;
        variable.Value = variable.IsRuntime ? null : input.Value ?? string.Empty;
        variable.UpdatedAt = now;
    }

    /// <summary>Why a variable's value can't contain a reserved sign: it would refer to another resource.</summary>
    /// <param name="sign">The sign found in the value.</param>
    /// <returns>The message for the value field.</returns>
    internal static string ReservedSignMessage(ReferenceSyntax sign) =>
        $"A value can't contain {sign.Prefix}: it always starts a reference, and a variable's value can't refer to a variable or an API key.";

    private static async Task<ValidationProblem?> ValidateAsync(VariableInputDto input, Guid? id, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (!ReferenceNames.IsValid(input.Name))
        {
            errors["name"] = [ReferenceNames.Rule];
        }
        else if (await db.Variables.AnyAsync(row => row.Name == input.Name && row.Id != id, cancellationToken))
        {
            // The column compares without case, so this finds Audience for audience too.
            errors["name"] = [NameInUse(input.Name)];
        }

        if (id is null)
        {
            await ApiEndpoints.CheckCapAsync(db.Variables, MaxPerWorkspace, "variables", errors, cancellationToken);
        }

        if (!Enum.IsDefined(input.Kind))
        {
            errors["kind"] = ["Choose static or runtime."];
        }
        else if (input.Kind == VariableKind.Runtime && input.Value is not null)
        {
            errors["value"] = ["A runtime variable has no value: a run sets it."];
        }
        else if (input.Value?.Length > Variable.MaxValueLength)
        {
            errors["value"] = [$"Keep the value to {Variable.MaxValueLength} characters."];
        }
        else if (input.Value is not null && ReferenceSyntax.FindAny(input.Value) is { } sign)
        {
            errors["value"] = [ReservedSignMessage(sign)];
        }

        return errors.Count == 0 ? null : TypedResults.ValidationProblem(errors, title: ProblemTitle);
    }
}
