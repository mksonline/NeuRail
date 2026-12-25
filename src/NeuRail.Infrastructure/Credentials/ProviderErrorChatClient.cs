using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Turns the common failures of model servers (unreachable, blocked, refused key, unknown model, busy, too slow) into
/// <see cref="WidgetException"/>s with a recommendation, so the run panel says what to do instead of "failed
/// unexpectedly". Anything else stays unexpected and is logged with a reference by the widget base class.
/// </summary>
/// <param name="inner">The provider's chat client.</param>
/// <param name="credentialName">The credential's name, for the messages.</param>
internal sealed class ProviderErrorChatClient(IChatClient inner, string credentialName) : DelegatingChatClient(inner)
{
    /// <inheritdoc />
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ProviderErrors.Classify(exception, cancellationToken) is { } failure)
        {
            throw ProviderErrors.Describe(
                options?.Tools is { Count: > 0 } ? ProviderErrors.WithTools(exception, failure) : failure, credentialName, options?.ModelId);
        }
    }
}
