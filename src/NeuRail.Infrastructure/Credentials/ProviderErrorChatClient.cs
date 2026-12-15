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
            throw Describe(failure, options?.ModelId);
        }
    }

    private WidgetException Describe(ProviderFailure failure, string? model) => failure.Kind switch
    {
        ProviderFailureKind.Blocked => new WidgetException(failure.Detail!, ProviderErrors.BlockedRecommendation),
        ProviderFailureKind.Unreachable => new WidgetException(
            $"Couldn't reach the model server of \"{credentialName}\".",
            "Check that the server is running and that the credential's base URL is right, then press Test under Credentials."),
        ProviderFailureKind.TimedOut => new WidgetException(
            $"The model server of \"{credentialName}\" didn't answer in time.", "Try again, or choose a smaller model."),
        ProviderFailureKind.Refused => new WidgetException(
            $"The model server refused the credential \"{credentialName}\".", "Check its API key under Credentials."),
        ProviderFailureKind.NotFound => new WidgetException(
            $"The model \"{model}\" isn't available on the server of \"{credentialName}\".",
            $"Check the model name in the widget. For Ollama, install it with: ollama pull {model}"),
        ProviderFailureKind.Busy => new WidgetException(
            $"The model server of \"{credentialName}\" is busy or out of quota.", "Wait a moment and try again, or check your plan with the provider."),
        ProviderFailureKind.Ollama => new WidgetException(
            $"Ollama couldn't answer: {failure.Detail}", "Check the model name, and that Ollama is up to date."),
        _ => new WidgetException(
            $"The model server of \"{credentialName}\" answered with an error ({failure.Status}).", "Try again. If it keeps failing, check the server's logs."),
    };
}
