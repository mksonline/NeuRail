namespace NeuRail.Web.Client.Api;

/// <summary>An assistant as the API returns it (R1.36): a saved model setup; it holds no secret.</summary>
/// <param name="Id">The assistant id.</param>
/// <param name="Name">The name widgets refer to it by.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Credential">The name of the credential it talks through.</param>
/// <param name="Model">The model.</param>
/// <param name="Role">The role's id, if any.</param>
/// <param name="RoleDials">The role's dial levels by dial id.</param>
/// <param name="SystemPrompt">Its own system prompt, if any.</param>
/// <param name="Temperature">The temperature, or the provider's default.</param>
/// <param name="MaxOutputTokens">The most tokens a reply may have, or the provider's default.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record AssistantDto(
    Guid Id,
    string Name,
    string? Description,
    string Credential,
    string Model,
    string? Role,
    IReadOnlyDictionary<string, string> RoleDials,
    string? SystemPrompt,
    double? Temperature,
    int? MaxOutputTokens,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>What creating or changing an assistant sends.</summary>
/// <param name="Name">The name, 1 to 64 characters.</param>
/// <param name="Description">An optional description, at most 200 characters.</param>
/// <param name="Credential">The name of a credential of the workspace.</param>
/// <param name="Model">The model.</param>
/// <param name="Role">A role's id, or none.</param>
/// <param name="RoleDials">The role's dial levels, 1 to 5, by dial id.</param>
/// <param name="SystemPrompt">An optional system prompt, at most 4000 characters.</param>
/// <param name="Temperature">From 0 to 2, or none for the provider's default.</param>
/// <param name="MaxOutputTokens">At least 1, or none for the provider's default.</param>
public sealed record AssistantInputDto(
    string Name,
    string? Description,
    string Credential,
    string Model,
    string? Role,
    IReadOnlyDictionary<string, string>? RoleDials,
    string? SystemPrompt,
    double? Temperature,
    int? MaxOutputTokens);

/// <summary>A page of assistants.</summary>
/// <param name="Items">The assistants on the page.</param>
/// <param name="Total">How many match the search.</param>
/// <param name="Page">The page served, from 1.</param>
/// <param name="PageSize">The page size.</param>
public sealed record AssistantPageDto(IReadOnlyList<AssistantDto> Items, int Total, int Page, int PageSize) : IListPageDto;

/// <summary>The result of an assistant's Test: whether it answered, and its reply.</summary>
/// <param name="Succeeded">Whether the model answered.</param>
/// <param name="Message">What happened.</param>
/// <param name="Recommendation">What to do when it failed.</param>
/// <param name="Reply">The model's reply, cut to 500 characters, when it answered.</param>
public sealed record AssistantTestDto(bool Succeeded, string Message, string? Recommendation, string? Reply);
