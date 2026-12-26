using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// What the engine reads from the run's workspace to fill references in (DEC-031): static variable values for
/// <c>$var:</c>, API key values for <c>$api:</c> with their host binding and usage limits (R1.51, DEC-047), and stamps of
/// the assistants, credentials and ontologies a step names, for its cache key. The host
/// registers one per request scope; without one, a run has no static variables and every key is refused.
/// </summary>
public interface IWorkspaceReferences
{
    /// <summary>Reads the workspace's static variables. Runtime variables have no value until a run sets them.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The values by name, ignoring case.</returns>
    Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Asks for an API key's value for one use: the key must exist, be bound to the target host (when it lists hosts)
    /// and be within its limits. Implementations count the use and audit a refusal without the value.
    /// </summary>
    /// <param name="use">Where the key would go.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The value, or why it was refused.</returns>
    Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken);

    /// <summary>
    /// Stamps the saved settings a property names, so the step cache key changes when they are edited: a widget reads an
    /// assistant, a credential or an ontology when it runs, so its own properties, which hold only the name, don't show the change.
    /// </summary>
    /// <param name="editor">The property's editor: <see cref="Editors.Assistant"/>, <see cref="Editors.Credential"/> or <see cref="Editors.Ontology"/>.</param>
    /// <param name="name">The name the property holds; for an ontology its reference, <c>$onto:Name</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Text that changes whenever the settings change, or <see langword="null"/> when nothing has that name.</returns>
    Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken);
}

/// <summary>One use of an API key: the step, the property and the host the value would go to.</summary>
/// <param name="Run">The run and the step.</param>
/// <param name="WidgetType">The widget's type id.</param>
/// <param name="Property">The property's id.</param>
/// <param name="Name">The key's name, as written after <c>$api:</c>.</param>
/// <param name="TargetHost">The host the value goes to, or <see langword="null"/> when the property names none or its URL isn't valid.</param>
public sealed record ApiKeyUse(RunInfo Run, string WidgetType, string Property, string Name, string? TargetHost);

/// <summary>The answer to an <see cref="ApiKeyUse"/>: the value, or a refusal with what to do.</summary>
public sealed class ApiKeyGrant
{
    private ApiKeyGrant(string? value, bool exists, string? message, string? recommendation)
    {
        Value = value;
        Exists = exists;
        Message = message;
        Recommendation = recommendation;
    }

    /// <summary>The key's value, or <see langword="null"/> when refused.</summary>
    public string? Value { get; }

    /// <summary>Whether the key exists; a refusal of a key that exists is FCH5006, a missing key FCH5005.</summary>
    public bool Exists { get; }

    /// <summary>Why the key was refused, safe to show: never the value.</summary>
    public string? Message { get; }

    /// <summary>What to do about the refusal.</summary>
    public string? Recommendation { get; }

    /// <summary>Grants a key.</summary>
    /// <param name="value">The key's value.</param>
    /// <returns>The grant.</returns>
    public static ApiKeyGrant Granted(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(value, true, null, null);
    }

    /// <summary>Refuses a key that exists.</summary>
    /// <param name="message">Why, without the value.</param>
    /// <param name="recommendation">What to do.</param>
    /// <returns>The refusal.</returns>
    public static ApiKeyGrant Refused(string message, string recommendation) => new(null, true, message, recommendation);

    /// <summary>Refuses a key that doesn't exist.</summary>
    /// <param name="name">The key's name.</param>
    /// <returns>The refusal.</returns>
    public static ApiKeyGrant Missing(string name) => new(
        null, false, $"This workspace has no API key named \"{name}\".", "Add it on the Credentials page, or pick another key.");

    /// <inheritdoc/>
    public override string ToString() => Value is null ? $"Refused: {Message}" : "Granted"; // never the value
}
