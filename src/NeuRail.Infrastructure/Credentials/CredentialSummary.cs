namespace NeuRail.Infrastructure.Credentials;

/// <summary>A stored credential without its secrets: what the API may show.</summary>
/// <param name="Id">The credential id.</param>
/// <param name="Name">The name widgets use.</param>
/// <param name="Kind">The kind id.</param>
/// <param name="Settings">The non-secret values by field id.</param>
/// <param name="HasSecret">Whether any secret value is stored; the values themselves never leave the server.</param>
/// <param name="IsLocal">Whether data sent with it stays on the user's machine or network.</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
public sealed record CredentialSummary(
    Guid Id, string Name, string Kind, IReadOnlyDictionary<string, string> Settings, bool HasSecret, bool IsLocal, DateTime UpdatedAt);
