using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>Gives widgets the settings of an assistant of the run's workspace (R1.36, DEC-030).</summary>
public interface IAssistantProvider
{
    /// <summary>Gets an assistant's settings. They hold no secret: the secret stays in the assistant's credential.</summary>
    /// <param name="assistant">The assistant the widget references.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The assistant's settings.</returns>
    /// <exception cref="WidgetException">The assistant doesn't exist in the workspace.</exception>
    Task<AssistantSettings> GetAsync(AssistantRef assistant, CancellationToken cancellationToken);
}

/// <summary>The settings of an assistant: everything LLM Chat needs besides the prompt.</summary>
public sealed record AssistantSettings
{
    /// <summary>The credential the assistant talks through.</summary>
    public required CredentialRef Credential { get; init; }

    /// <summary>The model, such as <c>llama3.2</c>.</summary>
    public required string Model { get; init; }

    /// <summary>The id of the assistant's role (<see cref="Roles.RoleCatalog"/>), if it has one.</summary>
    public string? Role { get; init; }

    /// <summary>The role's dial levels by dial id, as text from 1 to 5.</summary>
    public IReadOnlyDictionary<string, string>? RoleDials { get; init; }

    /// <summary>The assistant's own system prompt, added after the role's.</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>The temperature, from 0 to 2; the provider's default when <see langword="null"/>.</summary>
    public double? Temperature { get; init; }

    /// <summary>The most tokens a reply may have; the provider's default when <see langword="null"/>.</summary>
    public int? MaxOutputTokens { get; init; }
}
