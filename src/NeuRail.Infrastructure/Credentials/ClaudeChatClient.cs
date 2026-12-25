using System.Globalization;
using Anthropic;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Claude behind the same contract as every other model (R7.2, DEC-137), so widgets need no change. The library's own
/// adapter does the translation, thinking included; this class holds what is different about Claude:
/// <list type="bullet">
/// <item>it takes no temperature, top_p or top_k, so none is sent;</item>
/// <item>its output limit counts its thinking too, so <see cref="OutputLimit"/> leaves room for that;</item>
/// <item>an answer that was cut off or declined comes back as a success. Without tools it is a failure here, so no widget
/// takes half an answer for a whole one. With tools the caller reads <see cref="ChatResponse.FinishReason"/>, because it
/// decides what happens to the calls.</item>
/// </list>
/// </summary>
/// <param name="client">The library's client; this object disposes it.</param>
internal sealed class ClaudeChatClient(AnthropicClient client)
    : DelegatingChatClient(client.AsIChatClient(defaultModelId: null, defaultMaxOutputTokens: DefaultOutputLimit))
{
    /// <summary>The output limit when nobody set one, thinking included; the library's own is 1,024.</summary>
    public const int DefaultOutputLimit = 16_000;

    /// <summary>What a small limit gets on top, for the thinking that counts towards it.</summary>
    public const int ThinkingRoom = 8_000;

    /// <summary>
    /// The limit to send. A widget's limit is about its answer (the judge of Repeat Until asks for 200 tokens), but
    /// Claude's is about its thinking and its answer together, so 200 would often leave no answer at all. A limit below
    /// <see cref="DefaultOutputLimit"/> gets up to <see cref="ThinkingRoom"/> more; a larger one is sent as it is.
    /// </summary>
    /// <param name="asked">The limit someone set, or <see langword="null"/>.</param>
    /// <returns>The limit for the request.</returns>
    public static int OutputLimit(int? asked) =>
        asked is { } limit && limit >= DefaultOutputLimit ? limit : Math.Min((asked ?? DefaultOutputLimit) + ThinkingRoom, DefaultOutputLimit);

    /// <inheritdoc />
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = options?.Clone() ?? new ChatOptions();
        // The library would hand this its own client, and with it the key (DEC-106).
        request.RawRepresentationFactory = null;
        request.Temperature = null;
        request.TopP = null;
        request.TopK = null;
        request.MaxOutputTokens = OutputLimit(options?.MaxOutputTokens);

        var response = await base.GetResponseAsync(messages, request, cancellationToken).ConfigureAwait(false);
        return request.Tools is { Count: > 0 } || Problem(response.FinishReason, request.MaxOutputTokens.Value) is not { } problem
            ? response
            : throw WithUsage(problem, response.Usage);
    }

    /// <inheritdoc />
    /// <remarks>The whole answer in one go: whether it was cut off is known only at its end.</remarks>
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var update in (await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)).ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            client.Dispose();
        }

        base.Dispose(disposing);
    }

    private static WidgetException? Problem(ChatFinishReason? reason, int limit)
    {
        if (reason is null || reason == ChatFinishReason.Stop)
        {
            return null;
        }

        if (reason == ChatFinishReason.Length)
        {
            return new WidgetException(
                $"Claude's answer was cut off after {limit.ToString("N0", CultureInfo.InvariantCulture)} tokens, its thinking included, so it isn't used.",
                "Raise Max output tokens in the widget or its assistant, or ask for a shorter answer.");
        }

        return reason == ChatFinishReason.ContentFilter
            ? new WidgetException("Claude declined to answer this.", "Change the prompt or the input, or pick another model.")
            : new WidgetException("Claude stopped before its answer was complete, so it isn't used.", "Run it again. If it keeps happening, pick another model.");
    }

    // The tokens were spent, so they are counted although the step fails: the engine reads them from the exception.
    private static WidgetException WithUsage(WidgetException exception, UsageDetails? usage)
    {
        if (usage is not null)
        {
            exception.Data[nameof(UsageDetails)] = usage;
        }

        return exception;
    }
}
