using NeuRail.Core.Variables;

namespace NeuRail.Core.Model;

/// <summary>
/// A project's Configuration (R1.24): the default assistant for new LLM Chat widgets, the time each widget may take,
/// and which credentials, assistants and document stores the project may use. Optional in the project file
/// (<c>configuration</c>), so <see cref="ProjectDocument.FormatVersion"/> stays 1; a missing list allows everything.
/// </summary>
public sealed record ProjectConfiguration
{
    /// <summary>The most names a list may hold.</summary>
    public const int MaxNames = 200;

    /// <summary>The longest name in a list, in characters.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The longest time per widget a project may ask for, in seconds; the server's own limit also applies.</summary>
    public const int MaxWidgetTimeoutSeconds = 3600;

    /// <summary>The assistant new LLM Chat widgets start with, by name.</summary>
    public string? DefaultAssistant { get; init; }

    /// <summary>The time each widget may take, in seconds, up to the server's limit; the server's limit when <see langword="null"/>.</summary>
    public int? WidgetTimeoutSeconds { get; init; }

    /// <summary>The credentials the project may use, by name; all of them when <see langword="null"/>.</summary>
    public IReadOnlyList<string>? Credentials { get; init; }

    /// <summary>The assistants the project may use, by name; all of them when <see langword="null"/>.</summary>
    public IReadOnlyList<string>? Assistants { get; init; }

    /// <summary>The document stores the project may use, by name; all of them when <see langword="null"/>.</summary>
    public IReadOnlyList<string>? Stores { get; init; }

    /// <summary>The variables the project's workflows share (R9.8, DEC-161); <see langword="null"/> for none.</summary>
    public IReadOnlyList<ProjectVariable>? Variables { get; init; }

    /// <summary>
    /// The project's agents (R10.6, DEC-172): the workers its workflows pick by name; <see langword="null"/> for none.
    /// Each names an assistant and holds no secret.
    /// </summary>
    public IReadOnlyList<AgentDefinition>? Agents { get; init; }

    /// <summary>Whether nothing is set, so the file can leave the configuration out.</summary>
    /// <returns><see langword="true"/> when every setting is left at its default.</returns>
    public bool IsEmpty() =>
        string.IsNullOrWhiteSpace(DefaultAssistant) && WidgetTimeoutSeconds is null && Credentials is null && Assistants is null && Stores is null
        && Variables is not { Count: > 0 } && Agents is not { Count: > 0 };

    /// <summary>Whether a list allows a name: a missing list allows every name; names ignore case.</summary>
    /// <param name="allowed">The list, or <see langword="null"/>.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether the project may use it.</returns>
    public static bool Allows(IReadOnlyList<string>? allowed, string name) =>
        allowed is null || allowed.Contains(name, StringComparer.OrdinalIgnoreCase);
}
