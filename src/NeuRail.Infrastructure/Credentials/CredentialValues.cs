namespace NeuRail.Infrastructure.Credentials;

/// <summary>The field values of a stored credential, with its secrets decrypted. It never leaves the server.</summary>
/// <param name="Settings">The non-secret values by field id.</param>
/// <param name="Secrets">The secret values by field id.</param>
public sealed record CredentialValues(IReadOnlyDictionary<string, string> Settings, IReadOnlyDictionary<string, string> Secrets)
{
    /// <summary>No values, for kinds without fields.</summary>
    public static CredentialValues Empty { get; } = new(new Dictionary<string, string>(), new Dictionary<string, string>());

    /// <summary>Gets a field's value, secret or not.</summary>
    /// <param name="fieldId">The field id.</param>
    /// <returns>The value, or <see langword="null"/> when the field has none.</returns>
    public string? Get(string fieldId) =>
        Settings.TryGetValue(fieldId, out var setting) ? setting
        : Secrets.TryGetValue(fieldId, out var secret) ? secret
        : null;
}
