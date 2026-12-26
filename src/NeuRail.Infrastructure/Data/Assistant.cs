namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace assistant (DEC-162, R10.2): the AI. It says which provider it is, where that provider is, which models it
/// offers and which credential of the vault it sends, if any. It holds no secret: the secret stays in its credential,
/// which it names, and goes only to a host that credential is bound to (<see cref="Credentials.ModelConnections"/>).
/// <para>
/// Until a project's agents take them over (M36), it also keeps the role, prompt and limits of the preset it was
/// (R1.36, DEC-030).
/// </para>
/// </summary>
public sealed class Assistant : IWorkspaceOwned
{
    /// <summary>The longest name: a connection's name is an assistant's name since the vault (R10.4), so it is as long.</summary>
    public const int MaxNameLength = Credential.MaxNameLength;

    /// <summary>The most models an assistant lists.</summary>
    public const int MaxModels = 100;

    /// <summary>The longest stored settings or model list, as JSON.</summary>
    public const int MaxJsonLength = 24_000;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest model name.</summary>
    public const int MaxModelLength = 200;

    /// <summary>The longest system prompt.</summary>
    public const int MaxSystemPromptLength = 4000;

    /// <summary>The longest stored dial levels, as JSON.</summary>
    public const int MaxRoleDialsLength = 500;

    /// <summary>The assistant id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name, unique in the workspace whatever its case.</summary>
    public required string Name { get; set; }

    /// <summary>An optional description.</summary>
    public string? Description { get; set; }

    /// <summary>The provider's kind id (<see cref="Credentials.ICredentialKind.Id"/>), such as <c>ollama</c> or <c>claude</c>.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Where the provider is and how to talk to it, as a JSON object of the kind's fields that aren't secret, such as <c>{"baseUrl":"http://localhost:11434"}</c>.</summary>
    public string Settings { get; set; } = "{}";

    /// <summary>The models it offers, as a JSON array of names; the first is used when a widget names none.</summary>
    public string? Models { get; set; }

    /// <summary>The name of the credential in the vault whose secret it sends, or <see langword="null"/> for a provider that needs none.</summary>
    public string? CredentialName { get; set; }

    /// <summary>The model used when a widget names none, such as <c>llama3.2</c>: the first of <see cref="Models"/>.</summary>
    public required string Model { get; set; }

    /// <summary>The role's id (<see cref="Core.Roles.RoleCatalog"/>), if any.</summary>
    public string? Role { get; set; }

    /// <summary>The role's dial levels by dial id, as a JSON object of text values.</summary>
    public string? RoleDials { get; set; }

    /// <summary>An optional system prompt, added after the role's.</summary>
    public string? SystemPrompt { get; set; }

    /// <summary>The temperature, from 0 to 2, or the provider's default.</summary>
    public double? Temperature { get; set; }

    /// <summary>The most tokens a reply may have, or the provider's default.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>When it was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When it last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }
}
