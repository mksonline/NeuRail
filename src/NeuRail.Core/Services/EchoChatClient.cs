using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace NeuRail.Core.Services;

/// <summary>
/// The built-in offline chat model: it answers with <see cref="Prefix"/> followed by the last user message. It powers
/// the Echo credential, demos without an LLM, and deterministic tests (DEC-005). Asked for JSON
/// (<see cref="ChatResponseFormat.Json"/> or a JSON schema), it answers <see cref="JsonReply"/>, an empty object: valid JSON
/// that holds nothing, so a widget such as Extract finds no value instead of inventing one. It reports usage like a real
/// model, at <see cref="CharactersPerToken"/> characters per token, so demos and tests show token counts (DEC-091).
/// </summary>
public sealed class EchoChatClient : IChatClient
{
    /// <summary>The text every reply starts with.</summary>
    public const string Prefix = "ECHO: ";

    /// <summary>The model id reported when the request names none.</summary>
    public const string ModelId = "echo";

    /// <summary>The reply when the request asks for JSON.</summary>
    public const string JsonReply = "{}";

    /// <summary>Characters counted as one token in the usage it reports, the rule NeuRail's cost estimate uses.</summary>
    public const int CharactersPerToken = 4;

    private static readonly ChatClientMetadata Metadata = new("echo", defaultModelId: ModelId);

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();
        var prompt = messages.LastOrDefault(message => message.Role == ChatRole.User)?.Text ?? string.Empty;
        var reply = new ChatMessage(ChatRole.Assistant, options?.ResponseFormat is ChatResponseFormatJson ? JsonReply : Prefix + prompt);
        var usage = new UsageDetails
        {
            InputTokenCount = Tokens(messages.Sum(message => message.Text.Length)),
            OutputTokenCount = Tokens(reply.Text.Length),
        };
        usage.TotalTokenCount = usage.InputTokenCount + usage.OutputTokenCount;
        return Task.FromResult(new ChatResponse(reply) { ModelId = options?.ModelId ?? ModelId, Usage = usage });
    }

    /// <summary>Characters as tokens, rounded up: <see cref="CharactersPerToken"/> characters make one.</summary>
    private static long Tokens(int characters) => (characters + CharactersPerToken - 1) / CharactersPerToken;

    /// <inheritdoc />
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextContent(response.Text), new UsageContent(response.Usage!)]) { ModelId = response.ModelId };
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
