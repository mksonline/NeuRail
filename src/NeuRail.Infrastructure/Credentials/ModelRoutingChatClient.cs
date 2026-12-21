using System.Collections.Concurrent;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// One chat client per credential whose underlying SDK binds a client to a model: it picks, and keeps, a client for the
/// model each request names (<see cref="ChatOptions.ModelId"/>).
/// </summary>
/// <param name="create">Creates the client of a model.</param>
internal sealed class ModelRoutingChatClient(Func<string, IChatClient> create) : IChatClient
{
    private readonly ConcurrentDictionary<string, IChatClient> _clients = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        ClientFor(options).GetResponseAsync(messages, options, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        ClientFor(options).GetStreamingResponseAsync(messages, options, cancellationToken);

    /// <inheritdoc />
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _clients.Clear();
    }

    private IChatClient ClientFor(ChatOptions? options) => options?.ModelId is { Length: > 0 } model
        ? _clients.GetOrAdd(model, create)
        : throw new WidgetException("No model was chosen for this credential.", "Set the model in the widget, for example gpt-4o-mini.");
}
