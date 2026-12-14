namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace assistant (R1.36, DEC-030): a named model setup that LLM Chat can use instead of a credential and a model
/// of its own. It holds no secret: the secret stays in its credential, which it names.
/// </summary>
public sealed class Assistant : IWorkspaceOwned
{
    /// <summary>The longest name; names follow the variable rule.</summary>
    public const int MaxNameLength = 64;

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

    /// <summary>The name of the credential it talks through.</summary>
    public required string CredentialName { get; set; }

    /// <summary>The model, such as <c>llama3.2</c>.</summary>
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
