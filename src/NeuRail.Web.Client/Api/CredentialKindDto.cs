namespace NeuRail.Web.Client.Api;

/// <summary>A kind of connection and the fields of its form: an assistant's provider, or a database.</summary>
/// <param name="Id">The kind id.</param>
/// <param name="Name">The display name.</param>
/// <param name="Fields">The form fields, in order.</param>
/// <param name="IsAssistant">Whether it is an assistant's provider (DEC-171): its fields are on the Assistants page, and its secret field is a credential of the vault.</param>
public sealed record CredentialKindDto(string Id, string Name, IReadOnlyList<CredentialFieldDto> Fields, bool IsAssistant = false);
