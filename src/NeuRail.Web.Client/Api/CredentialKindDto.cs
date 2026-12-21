namespace NeuRail.Web.Client.Api;

/// <summary>A kind of credential and the fields of its form.</summary>
/// <param name="Id">The kind id.</param>
/// <param name="Name">The display name.</param>
/// <param name="Fields">The form fields, in order.</param>
public sealed record CredentialKindDto(string Id, string Name, IReadOnlyList<CredentialFieldDto> Fields);
