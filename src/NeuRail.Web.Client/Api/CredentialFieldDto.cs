namespace NeuRail.Web.Client.Api;

/// <summary>A field of a credential form.</summary>
/// <param name="Id">The field id.</param>
/// <param name="Label">The label.</param>
/// <param name="Secret">Whether it is a write-only secret.</param>
/// <param name="Required">Whether it needs a value.</param>
/// <param name="Placeholder">A hint for the empty field.</param>
/// <param name="DefaultValue">The value a new credential starts with.</param>
/// <param name="Description">An optional explanation.</param>
public sealed record CredentialFieldDto(
    string Id, string Label, bool Secret, bool Required, string? Placeholder, string? DefaultValue, string? Description);
