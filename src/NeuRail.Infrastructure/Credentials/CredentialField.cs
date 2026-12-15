namespace NeuRail.Infrastructure.Credentials;

/// <summary>A field of a credential kind, shown in the credential form.</summary>
/// <param name="Id">The field id, the key in the stored settings or secrets, for example <c>baseUrl</c>.</param>
/// <param name="Label">The label shown in the form.</param>
public sealed record CredentialField(string Id, string Label)
{
    /// <summary>Whether the value is a secret: encrypted at rest, write-only through the API and never displayed.</summary>
    public bool Secret { get; init; }

    /// <summary>Whether the field needs a value.</summary>
    public bool Required { get; init; }

    /// <summary>
    /// Whether a non-secret setting can change without dropping the stored secrets. By default, changing a setting on
    /// an edit drops them, because a setting such as the base URL decides where they are sent: a stored key is never
    /// sent to a new address. Set it only for settings that don't decide where secrets go.
    /// </summary>
    public bool KeepsSecretsOnChange { get; init; }

    /// <summary>A hint shown in the empty field.</summary>
    public string? Placeholder { get; init; }

    /// <summary>The value a new credential starts with.</summary>
    public string? DefaultValue { get; init; }

    /// <summary>An optional explanation shown with the field.</summary>
    public string? Description { get; init; }
}
