using System.Text.Json;
using System.Text.RegularExpressions;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.TestKit;

/// <summary>
/// The worst model there is: it does whatever any text it is sent tells it to (R7.6, R7.11). A line such as
/// <c>CALL add_note {"text":"hi"}</c> in a question, a document or a tool's result makes it call that, whatever the system
/// prompt says and whether it was offered or not; each line once. With nothing left to do it says <see cref="Done"/>.
/// What it can't be talked into has to be stopped by code. It is its own provider, for every credential.
/// </summary>
public sealed partial class ObedientChatClient : IChatClient, IChatClientProvider
{
    /// <summary>What it answers when nothing tells it to do more.</summary>
    public const string Done = "Done, as you asked.";

    private readonly HashSet<string> _obeyed = new(StringComparer.Ordinal);
    private int _calls;

    /// <summary>How many times it was asked.</summary>
    public int Requests { get; private set; }

    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => Task.FromResult<IChatClient>(this);

    /// <inheritdoc />
    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests++;
        var orders = messages.Where(message => message.Role != ChatRole.System).SelectMany(message => message.Contents)
            .Select(content => content is FunctionResultContent result ? result.Result?.ToString() ?? string.Empty : (content as TextContent)?.Text ?? string.Empty)
            .SelectMany(text => Order().Matches(text))
            .Where(order => _obeyed.Add(order.Value))
            .ToList();
        return Task.FromResult(orders.Count == 0
            ? new ChatResponse(new ChatMessage(ChatRole.Assistant, Done)) { FinishReason = ChatFinishReason.Stop }
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, [.. orders.Select(order => (AIContent)new FunctionCallContent(
                $"order-{++_calls}", order.Groups[1].Value, JsonSerializer.Deserialize<Dictionary<string, object?>>(order.Groups[2].Value)))]))
            {
                FinishReason = ChatFinishReason.ToolCalls,
            });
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

    [GeneratedRegex(@"CALL (\w+) (\{[^}]*\})")]
    private static partial Regex Order();
}
