using NeuRail.Infrastructure.Credentials;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;

namespace NeuRail.Web.Api;

/// <summary>Credentials of the current workspace: <c>/api/v1/credentials</c> (R1.16). Secrets never leave the server.</summary>
internal static class CredentialEndpoints
{
    /// <summary>Maps the credential endpoints.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    public static void MapCredentialEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/credential-kinds", ListKinds);
        api.MapGet("/credentials", ListAsync);
        api.MapPost("/credentials", CreateAsync);
        api.MapPut("/credentials/{id:guid}", UpdateAsync);
        api.MapDelete("/credentials/{id:guid}", DeleteAsync);
        api.MapPost("/credentials/{id:guid}/test", TestAsync).RequireRateLimiting(RateLimits.CredentialTest);
    }

    private static Ok<List<CredentialKindDto>> ListKinds(CredentialKindRegistry kinds) => TypedResults.Ok(kinds.Kinds.Select(ToDto).ToList());

    private static async Task<Ok<List<CredentialDto>>> ListAsync(CredentialService credentials, CancellationToken cancellationToken) =>
        TypedResults.Ok((await credentials.ListAsync(cancellationToken)).Select(ToDto).ToList());

    private static CredentialKindDto ToDto(ICredentialKind kind) => new(
        kind.Id,
        kind.Name,
        [.. kind.Fields.Select(field => new CredentialFieldDto(
            field.Id, field.Label, field.Secret, field.Required, field.Placeholder, field.DefaultValue, field.Description))],
        kind.IsAssistant);

    private static CredentialDto ToDto(CredentialSummary credential) => new(
        credential.Id, credential.Name, credential.Kind, credential.Settings, credential.HasSecret, credential.IsLocal, ApiEndpoints.Utc(credential.UpdatedAt));

    private static CredentialInput ToInput(CredentialInputDto input) => new(
        input.Name ?? string.Empty,
        input.Kind ?? string.Empty,
        input.Settings ?? new Dictionary<string, string?>(),
        input.Secrets ?? new Dictionary<string, string?>());

    private static ValidationProblem Problem(CredentialResult result) => TypedResults.ValidationProblem(
        result.Problems.GroupBy(problem => problem.Field).ToDictionary(group => group.Key, group => group.Select(problem => problem.Message).ToArray()),
        title: "The credential has problems.");

    private static async Task<Results<ValidationProblem, Created<CredentialDto>>> CreateAsync(
        CredentialInputDto input, HttpContext context, CredentialService credentials, CancellationToken cancellationToken)
    {
        var result = await credentials.CreateAsync(ToInput(input), ApiEndpoints.Actor(context), cancellationToken);
        return result.Credential is { } saved
            ? TypedResults.Created($"/api/v1/credentials/{saved.Id}", ToDto(saved))
            : Problem(result);
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<CredentialDto>>> UpdateAsync(
        Guid id, CredentialInputDto input, HttpContext context, CredentialService credentials, CancellationToken cancellationToken)
    {
        var result = await credentials.UpdateAsync(id, ToInput(input), ApiEndpoints.Actor(context), cancellationToken);
        return result switch
        {
            null => TypedResults.NotFound(),
            { Credential: { } saved } => TypedResults.Ok(ToDto(saved)),
            _ => Problem(result),
        };
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, HttpContext context, CredentialService credentials, CancellationToken cancellationToken) =>
        await credentials.DeleteAsync(id, ApiEndpoints.Actor(context), cancellationToken) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<NotFound, Ok<CredentialTestDto>>> TestAsync(Guid id, CredentialService credentials, CancellationToken cancellationToken) =>
        await credentials.TestAsync(id, cancellationToken) is { } result
            ? TypedResults.Ok(new CredentialTestDto(result.Succeeded, result.Message, result.Recommendation))
            : TypedResults.NotFound();
}
