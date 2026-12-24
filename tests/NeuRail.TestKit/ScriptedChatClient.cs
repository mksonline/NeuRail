using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.TestKit;

/// <summary>
/// A model that follows a script: each call gets the next reply, whatever was asked, so a test decides what the model
/// calls, says or fails with (R7.3). It keeps what it was sent. It is its own provider, for every credential.
/// </summary>
public sealed class ScriptedChatClient : IChatClient, IChatClientProvider
{
    private readonly Queue<Func<IReadOnlyList<ChatMessage>, ChatResponse>> _replies = new();
    private readonly List<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> _requests = [];
    private readonly Func<string, string>? _always;

    /// <summary>Creates a model that says the given texts in order, and then what the other methods add.</summary>
    /// <param name="replies">The texts.</param>
    public ScriptedChatClient(params string[] replies)
    {
        foreach (var reply in replies)
        {
            Says(reply);
        }
    }

    /// <summary>Creates a model that answers every call once its script is used up.</summary>
    /// <param name="always">Makes the answer from the last message's text.</param>
    public ScriptedChatClient(Func<string, string> always) => _always = always;

    /// <summary>What was sent, one entry per call, as it was at that moment.</summary>
    public IReadOnlyList<(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)> Requests => _requests;

    /// <summary>Adds a reply that calls something.</summary>
    /// <param name="calls">The calls: a name and its arguments each. Their ids are <c>call-1</c>, <c>call-2</c> and so on.</param>
    /// <returns>This client.</returns>
    public ScriptedChatClient Calls(params (string Name, IDictionary<string, object?>? Arguments)[] calls) => Reply(new ChatResponse(
        new ChatMessage(ChatRole.Assistant, [.. calls.Select((call, i) => (AIContent)new FunctionCallContent($"call-{i + 1}", call.Name, call.Arguments))]))
    {
        FinishReason = ChatFinishReason.ToolCalls,
    });

    /// <summary>Adds a reply with text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="reason">Why the model stopped.</param>
    /// <returns>This client.</returns>
    public ScriptedChatClient Says(string text, ChatFinishReason? reason = null) =>
        Reply(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = reason ?? ChatFinishReason.Stop });

    /// <summary>Adds a reply.</summary>
    /// <param name="response">The reply.</param>
    /// <returns>This client.</returns>
    public ScriptedChatClient Reply(ChatResponse response) => Reply(_ => response);

    /// <summary>Adds a reply made from what was sent, or a failure when it throws.</summary>
    /// <param name="reply">Makes the reply.</param>
    /// <returns>This client.</returns>
    public ScriptedChatClient Reply(Func<IReadOnlyList<ChatMessage>, ChatResponse> reply)
    {
        _replies.Enqueue(reply);
        return this;
    }

    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => Task.FromResult<IChatClient>(this);

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sent = messages.ToList();
        _requests.Add((sent, options?.Clone()));
        return _replies.TryDequeue(out var reply)
            ? Task.FromResult(reply(sent))
            : _always is not null ? Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _always(sent[^1].Text))) { FinishReason = ChatFinishReason.Stop })
            : throw new InvalidOperationException($"The script has no reply for call {_requests.Count}.");
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    /// <inheritdoc />
    public void Dispose()
    {
        // Nothing to release.
    }
}
