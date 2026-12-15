using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>Answers every credential with whatever <paramref name="get"/> returns or throws.</summary>
internal sealed class FakeChatClientProvider(Func<CredentialRef, IChatClient> get) : IChatClientProvider
{
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => Task.FromResult(get(credential));
}

/// <summary>Records the messages and options it was sent and answers "OK".</summary>
internal sealed class RecordingChatClient : IChatClient
{
    public List<ChatMessage> Messages { get; } = [];

    public ChatOptions? Options { get; private set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Messages.AddRange(messages);
        Options = options;
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "OK")));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
        // Nothing to release.
    }
}
