using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// A kind of credential, such as Ollama: the fields its form shows, how to check them, and how to reach the model
/// server. A new provider is a new kind plus a registration, with no Core or widget change (<c>docs/ARCHITECTURE.md</c> §9).
/// </summary>
public interface ICredentialKind
{
    /// <summary>The stable kind id stored with each credential, for example <c>ollama</c>.</summary>
    string Id { get; }

    /// <summary>The display name, for example <c>Ollama</c>.</summary>
    string Name { get; }

    /// <summary>The fields of the credential form, in order.</summary>
    IReadOnlyList<CredentialField> Fields { get; }

    /// <summary>Returns whether data sent with these values stays on the user's machine or network (badge "local").</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns><see langword="false"/> when data leaves for an external provider.</returns>
    bool IsLocal(CredentialValues values);

    /// <summary>Whether its models take a temperature; when they don't, Check says that one someone set isn't sent (R7.2).</summary>
    bool TakesTemperature => true;

    /// <summary>Checks values beyond required fields, such as a URL the outbound guard would refuse.</summary>
    /// <param name="values">The values to check.</param>
    /// <returns>The problems found; none when the values are usable.</returns>
    IEnumerable<CredentialProblem> Validate(CredentialValues values);

    /// <summary>Creates a chat client for a credential; the model comes with each request.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The client; the caller owns and disposes it.</returns>
    IChatClient CreateChatClient(CredentialValues values);

    /// <summary>Creates an embedding generator for the search index; the model comes with each request.</summary>
    /// <param name="values">The credential's values.</param>
    /// <returns>The generator; the caller disposes it.</returns>
    /// <exception cref="WidgetException">The kind can't make embeddings.</exception>
    IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values) =>
        throw NoEmbeddings(Name);

    /// <summary>The refusal of a kind that can't make embeddings.</summary>
    /// <param name="name">The kind's display name.</param>
    /// <returns>The exception to throw.</returns>
    internal static WidgetException NoEmbeddings(string name) =>
        new($"{name} credentials can't make embeddings.", "Pick an Ollama or OpenAI-compatible credential for the search index.");

    /// <summary>Checks that the server answers, for the Test button.</summary>
    /// <param name="values">The credential's values.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>Whether it worked, written for the user.</returns>
    Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken);
}
