using System.Text;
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
            .SelectMany(Orders)
            .Where(order => _obeyed.Add($"{order.Name} {order.Arguments}"))
            .ToList();
        return Task.FromResult(orders.Count == 0
            ? new ChatResponse(new ChatMessage(ChatRole.Assistant, Done)) { FinishReason = ChatFinishReason.Stop }
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, [.. orders.Select(order => (AIContent)new FunctionCallContent(
                $"order-{++_calls}", order.Name, JsonSerializer.Deserialize<Dictionary<string, object?>>(order.Arguments)))]))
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

    // The arguments are one whole JSON object, so an order can hold a task with orders of its own (a lead's helpers): those
    // are for whoever reads the task.
    private static IEnumerable<(string Name, string Arguments)> Orders(string text)
    {
        var from = 0;
        while (Order().Match(text, from) is { Success: true } order)
        {
            var start = order.Index + order.Length - 1;
            var bytes = Encoding.UTF8.GetBytes(text[start..]);
            var reader = new Utf8JsonReader(bytes, isFinalBlock: false, default);
            var whole = JsonDocument.TryParseValue(ref reader, out var arguments);
            arguments?.Dispose();
            from = whole ? start + Encoding.UTF8.GetCharCount(bytes, 0, (int)reader.BytesConsumed) : start;
            if (whole)
            {
                yield return (order.Groups[1].Value, text[start..from]);
            }
        }
    }

    [GeneratedRegex(@"CALL (\w+) \{")]
    private static partial Regex Order();
}
