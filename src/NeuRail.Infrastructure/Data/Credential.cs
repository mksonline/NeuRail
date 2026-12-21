namespace NeuRail.Infrastructure.Data;

/// <summary>
/// Named connection settings, referenced by widgets through their name. Non-secret fields are stored as JSON; secret
/// fields are encrypted by the credential vault and never leave the server.
/// </summary>
public sealed class Credential : IWorkspaceOwned
{
    /// <summary>The longest credential name.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The credential id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name widgets use to reference it, unique in the workspace, for example <c>Local Ollama</c>.</summary>
    public required string Name { get; set; }

    /// <summary>The credential kind id, for example <c>ollama</c>.</summary>
    public required string Kind { get; set; }

    /// <summary>The non-secret field values as a JSON object, for example <c>{"baseUrl":"http://localhost:11434"}</c>.</summary>
    public string Settings { get; set; } = "{}";

    /// <summary>The secret field values as a JSON object protected by the credential vault, or <see langword="null"/> when there are none.</summary>
    public string? ProtectedSecrets { get; set; }

    /// <summary>When the credential was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the credential last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }
}
