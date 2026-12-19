namespace NeuRail.Web.Client.Api;

/// <summary>A credential to create or change.</summary>
/// <param name="Name">The name widgets will use.</param>
/// <param name="Kind">The kind id; it can't change once the credential exists.</param>
/// <param name="Settings">The non-secret values by field id.</param>
/// <param name="Secrets">Secret values by field id: a field left out keeps its value, an empty value clears it.</param>
public sealed record CredentialInputDto(
    string Name, string Kind, IReadOnlyDictionary<string, string?> Settings, IReadOnlyDictionary<string, string?> Secrets);
