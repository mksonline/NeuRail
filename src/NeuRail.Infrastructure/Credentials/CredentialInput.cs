namespace NeuRail.Infrastructure.Credentials;

/// <summary>A credential as the user entered it.</summary>
/// <param name="Name">The name widgets will use.</param>
/// <param name="Kind">The kind id; it can't change once the credential exists.</param>
/// <param name="Settings">The non-secret values by field id; an empty value means not set.</param>
/// <param name="Secrets">
/// The secret values by field id. A field that isn't listed keeps its stored value, an empty value clears it, and any
/// other value replaces it: secrets are write-only.
/// </param>
public sealed record CredentialInput(
    string Name, string Kind, IReadOnlyDictionary<string, string?> Settings, IReadOnlyDictionary<string, string?> Secrets);
