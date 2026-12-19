using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.TestKit;

/// <summary>
/// Answers every credential with Core's <see cref="EchoChatClient"/>, so chat widgets run offline and
/// deterministically in tests. It records which credentials were asked for and what was sent. In JSON mode
/// (<see cref="ReplyWith"/>) it answers with the given replies in order, as a model asked for JSON would, which Extract's
/// tests use; once they run out, Echo answers again.
/// </summary>
public sealed class EchoChatClientProvider : IChatClientProvider
{
    private readonly List<CredentialRef> _requests = [];
    private readonly List<IReadOnlyList<ChatMessage>> _sent = [];
    private readonly Queue<string> _replies = new();

    /// <summary>The credentials asked for so far, in order.</summary>
    public IReadOnlyList<CredentialRef> Requests => _requests;

    /// <summary>The messages of each call to a client, in order.</summary>
    public IReadOnlyList<IReadOnlyList<ChatMessage>> Sent => _sent;

    /// <summary>Queues replies, such as JSON, that the next calls get instead of Echo's.</summary>
    /// <param name="replies">The replies, in order.</param>
    /// <returns>This provider.</returns>
    public EchoChatClientProvider ReplyWith(params string[] replies)
    {
        foreach (var reply in replies)
        {
            _replies.Enqueue(reply);
        }

        return this;
    }

    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Add(credential);
        return Task.FromResult<IChatClient>(new RecordingClient(this));
    }

    private sealed class RecordingClient(EchoChatClientProvider owner) : DelegatingChatClient(new EchoChatClient())
    {
        public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            owner._sent.Add(list);
            return owner._replies.TryDequeue(out var reply)
                ? Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)) { ModelId = options?.ModelId })
                : base.GetResponseAsync(list, options, cancellationToken);
        }
    }
}
