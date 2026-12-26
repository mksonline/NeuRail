namespace NeuRail.Web.Client.Api;

/// <summary>
/// An assistant as the API returns it (R10.2, DEC-171): the AI, which is a provider, where it is, the models it offers
/// and the name of its credential. It holds no secret.
/// </summary>
/// <param name="Id">The assistant id.</param>
/// <param name="Name">The name widgets refer to it by.</param>
/// <param name="Description">An optional description.</param>
/// <param name="Provider">The provider's kind id, such as <c>ollama</c> or <c>claude</c>.</param>
/// <param name="Settings">The provider's values by field id, such as its address; never a secret.</param>
/// <param name="Credential">The name of the credential whose secret it sends, if its provider needs one.</param>
/// <param name="Models">The models it offers, the default first.</param>
/// <param name="IsLocal">Whether data sent through it stays on this computer or the private network.</param>
/// <param name="Role">The saved setup's role id, if any.</param>
/// <param name="RoleDials">The role's dial levels by dial id.</param>
/// <param name="SystemPrompt">The saved setup's own system prompt, if any.</param>
/// <param name="Temperature">The temperature, or the provider's default.</param>
/// <param name="MaxOutputTokens">The most tokens a reply may have, or the provider's default.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record AssistantDto(
    Guid Id,
    string Name,
    string? Description,
    string Provider,
    IReadOnlyDictionary<string, string> Settings,
    string? Credential,
    IReadOnlyList<string> Models,
    bool IsLocal,
    string? Role,
    IReadOnlyDictionary<string, string> RoleDials,
    string? SystemPrompt,
    double? Temperature,
    int? MaxOutputTokens,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    /// <summary>The model it uses when none is picked: the first it offers, or none.</summary>
    public string Model => Models.Count > 0 ? Models[0] : string.Empty;
}

/// <summary>What creating or changing an assistant sends.</summary>
/// <param name="Name">The name, 1 to 100 characters.</param>
/// <param name="Description">An optional description, at most 200 characters.</param>
/// <param name="Provider">A provider's kind id.</param>
/// <param name="Settings">The provider's values by field id; never a secret.</param>
/// <param name="Credential">The name of a credential of the workspace, or none.</param>
/// <param name="Models">The models it offers, the default first; at most 100.</param>
/// <param name="Role">A role's id, or none.</param>
/// <param name="RoleDials">The role's dial levels, 1 to 5, by dial id.</param>
/// <param name="SystemPrompt">An optional system prompt, at most 4000 characters.</param>
/// <param name="Temperature">From 0 to 2, or none for the provider's default.</param>
/// <param name="MaxOutputTokens">At least 1, or none for the provider's default.</param>
public sealed record AssistantInputDto(
    string Name,
    string? Description,
    string Provider,
    IReadOnlyDictionary<string, string>? Settings,
    string? Credential,
    IReadOnlyList<string>? Models,
    string? Role = null,
    IReadOnlyDictionary<string, string>? RoleDials = null,
    string? SystemPrompt = null,
    double? Temperature = null,
    int? MaxOutputTokens = null);

/// <summary>What asking a provider for its models sends: an assistant as the form holds it, saved or not.</summary>
/// <param name="Name">The assistant's name, for messages.</param>
/// <param name="Provider">A provider's kind id.</param>
/// <param name="Settings">The provider's values by field id; never a secret.</param>
/// <param name="Credential">The name of a credential of the workspace, or none.</param>
public sealed record AssistantModelsInputDto(string? Name, string Provider, IReadOnlyDictionary<string, string>? Settings, string? Credential);

/// <summary>The models a provider offers, or why they couldn't be listed.</summary>
/// <param name="Succeeded">Whether the provider answered.</param>
/// <param name="Models">The model names, at most 100.</param>
/// <param name="Message">What went wrong, or that the provider lists none.</param>
/// <param name="Recommendation">What to do about it.</param>
public sealed record AssistantModelsDto(bool Succeeded, IReadOnlyList<string> Models, string? Message, string? Recommendation);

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
