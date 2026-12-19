using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace NeuRail.Core.Services;

/// <summary>
/// The built-in offline chat model: it answers with <see cref="Prefix"/> followed by the last user message. It powers
/// the Echo credential, demos without an LLM, and deterministic tests (DEC-005). Asked for JSON
/// (<see cref="ChatResponseFormat.Json"/> or a JSON schema), it answers <see cref="JsonReply"/>, an empty object: valid JSON
/// that holds nothing, so a widget such as Extract finds no value instead of inventing one.
/// </summary>
public sealed class EchoChatClient : IChatClient
{
    /// <summary>The text every reply starts with.</summary>
    public const string Prefix = "ECHO: ";

    /// <summary>The model id reported when the request names none.</summary>
    public const string ModelId = "echo";

    /// <summary>The reply when the request asks for JSON.</summary>
    public const string JsonReply = "{}";

    private static readonly ChatClientMetadata Metadata = new("echo", defaultModelId: ModelId);

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = messages.LastOrDefault(message => message.Role == ChatRole.User)?.Text ?? string.Empty;
        var reply = new ChatMessage(ChatRole.Assistant, options?.ResponseFormat is ChatResponseFormatJson ? JsonReply : Prefix + prompt);
        return Task.FromResult(new ChatResponse(reply) { ModelId = options?.ModelId ?? ModelId });
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text) { ModelId = response.ModelId };
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null)
        {
            return null;
        }

        return serviceType == typeof(ChatClientMetadata) ? Metadata : serviceType.IsInstanceOfType(this) ? this : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Nothing to release.
    }
}
