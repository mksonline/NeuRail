using NeuRail.Core.Widgets;
using System.ClientModel;
using NeuRail.Infrastructure.Network;
using OllamaSharp.Models.Exceptions;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>What went wrong when talking to a model server.</summary>
internal enum ProviderFailureKind
{
    /// <summary>The outbound request guard refused the address.</summary>
    Blocked,

    /// <summary>No answer at all: refused connection, unknown host, broken network.</summary>
    Unreachable,

    /// <summary>The server refused the credential (401 or 403).</summary>
    Refused,

    /// <summary>The server doesn't know the model or the path (404, or Ollama's "not found").</summary>
    NotFound,

    /// <summary>The server is busy or out of quota (429).</summary>
    Busy,

    /// <summary>The server answered with another error status.</summary>
    ServerError,

    /// <summary>The server didn't answer in time.</summary>
    TimedOut,

    /// <summary>Ollama reported another error.</summary>
    Ollama,
}

/// <summary>A classified model server failure.</summary>
/// <param name="Kind">What went wrong.</param>
/// <param name="Status">The HTTP status the server answered with, when it answered.</param>
/// <param name="Detail">A message safe to show the user: the guard's reason or Ollama's error.</param>
internal sealed record ProviderFailure(ProviderFailureKind Kind, int? Status = null, string? Detail = null);

/// <summary>
/// Classifies the failures of model servers for the Test button and the chat clients, which word them for their own
/// context (rule of two). OllamaSharp reports error statuses as <see cref="HttpRequestException"/>s with a status code,
/// the OpenAI SDK as <see cref="ClientResultException"/>s.
/// </summary>
internal static class ProviderErrors
{
    /// <summary>The recommendation shown when the outbound request guard refuses an address.</summary>
    public const string BlockedRecommendation =
        "Use another address in the credential, or ask whoever runs this NeuRail server about Flowchemy:Network:AllowPrivateNetworks.";

    /// <summary>Turns a classified failure of a credential's model server into the message a widget shows.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="credentialName">The credential's name.</param>
    /// <param name="model">The model asked for, if any.</param>
    /// <returns>The exception to throw.</returns>
    public static WidgetException Describe(ProviderFailure failure, string credentialName, string? model) => failure.Kind switch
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

    /// <summary>Classifies a failure.</summary>
    /// <param name="exception">What the provider threw.</param>
    /// <param name="cancellationToken">The caller's token; a cancellation the caller asked for is not a failure.</param>
    /// <returns>The failure, or <see langword="null"/> when it isn't a known provider failure.</returns>
    public static ProviderFailure? Classify(Exception exception, CancellationToken cancellationToken)
    {
        if (Find<OutboundRequestBlockedException>(exception) is { } blocked)
        {
            return new ProviderFailure(ProviderFailureKind.Blocked, Detail: blocked.Message);
        }

        if (Find<OllamaException>(exception) is { } ollama)
        {
            var notFound = ollama.Message.Contains("not found", StringComparison.OrdinalIgnoreCase);
            return new ProviderFailure(notFound ? ProviderFailureKind.NotFound : ProviderFailureKind.Ollama, Detail: ollama.Message);
        }

        var status = exception is ClientResultException { Status: > 0 } result
            ? result.Status
            : (int?)Find<HttpRequestException>(exception)?.StatusCode;
        if (status is { } answered)
        {
            return new ProviderFailure(
                answered switch
                {
                    401 or 403 => ProviderFailureKind.Refused,
                    404 => ProviderFailureKind.NotFound,
                    429 => ProviderFailureKind.Busy,
                    _ => ProviderFailureKind.ServerError,
                },
                answered);
        }

        if (Find<HttpRequestException>(exception) is not null)
        {
            return new ProviderFailure(ProviderFailureKind.Unreachable);
        }

        return exception is OperationCanceledException && !cancellationToken.IsCancellationRequested
            ? new ProviderFailure(ProviderFailureKind.TimedOut)
            : null;
    }

    /// <summary>Finds an exception of a type in an exception or its inner exceptions.</summary>
    /// <typeparam name="T">The exception type.</typeparam>
    /// <param name="exception">The outer exception.</param>
    /// <returns>The first match, outermost first, or <see langword="null"/>.</returns>
    public static T? Find<T>(Exception exception)
        where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}
