using System.ClientModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic.Exceptions;
using NeuRail.Core.Security;
using NeuRail.Core.Widgets;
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

    /// <summary>The server is busy or out of quota (429, or Claude's 503 and 529).</summary>
    Busy,

    /// <summary>The account has no credit left, or reached the most it may spend.</summary>
    OutOfCredit,

    /// <summary>The server doesn't accept this request, and said why.</summary>
    Rejected,

    /// <summary>The model can't call the tools it was offered.</summary>
    ToolsUnsupported,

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
/// <param name="Detail">A message safe to show the user: the guard's reason, or what Ollama or Claude said about the request.</param>
/// <param name="Advice">What to do about it, when this provider has something better to say than the general advice.</param>
internal sealed record ProviderFailure(ProviderFailureKind Kind, int? Status = null, string? Detail = null, string? Advice = null);

/// <summary>
/// Classifies the failures of model servers for the Test button and the chat clients, which word them for their own
/// context (rule of two). OllamaSharp reports error statuses as <see cref="HttpRequestException"/>s with a status code,
/// the OpenAI SDK as <see cref="ClientResultException"/>s, and Anthropic's as <see cref="AnthropicApiException"/>s.
/// </summary>
internal static partial class ProviderErrors
{
    /// <summary>The recommendation shown when the outbound request guard refuses an address.</summary>
    public const string BlockedRecommendation =
        "Use another address in the credential, or ask an administrator whether this server may reach private network addresses.";

    /// <summary>The recommendation shown when the account behind a key can't pay for the call.</summary>
    public const string OutOfCreditRecommendation = "Add credit or raise the spending limit in the provider's console, or use another assistant.";

    /// <summary>A model that can call tools and runs on an ordinary computer, for the message that a model can't.</summary>
    public const string ModelWithTools = "qwen3:4b";

    // The most characters of a provider's own message that are shown.
    private const int MaxDetail = 300;

    /// <summary>Turns a classified failure of an assistant's model server into the message a widget shows.</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="credentialName">The assistant's name.</param>
    /// <param name="model">The model asked for, if any.</param>
    /// <returns>The exception to throw.</returns>
    public static WidgetException Describe(ProviderFailure failure, string credentialName, string? model) => failure.Kind switch
    {
        ProviderFailureKind.Blocked => new WidgetException(failure.Detail!, ProviderErrors.BlockedRecommendation),
        ProviderFailureKind.Unreachable => new WidgetException(
            $"Couldn't reach the model server of \"{credentialName}\".",
            "Check that the server is running and that the assistant's address is right, then press Test under Assistants."),
        ProviderFailureKind.TimedOut => new WidgetException(
            $"The model server of \"{credentialName}\" didn't answer in time.", "Try again, or choose a smaller model."),
        ProviderFailureKind.Refused => new WidgetException(
            $"The model server refused the key of \"{credentialName}\".", "Check the secret of its credential under Credentials."),
        ProviderFailureKind.NotFound => new WidgetException(
            $"The model \"{model}\" isn't available on the server of \"{credentialName}\".",
            failure.Advice ?? $"Check the model name in the widget. For Ollama, install it with: ollama pull {model}"),
        ProviderFailureKind.Busy => new WidgetException(
            $"The model server of \"{credentialName}\" is busy or out of quota.", "Wait a moment and try again, or check your plan with the provider."),
        ProviderFailureKind.OutOfCredit => new WidgetException(
            $"The account behind \"{credentialName}\" has no credit left, or reached its spending limit.", OutOfCreditRecommendation),
        ProviderFailureKind.Rejected => new WidgetException(
            $"The model server of \"{credentialName}\" didn't accept the request: {failure.Detail}", "Check the model name and the widget's settings, or send less text."),
        ProviderFailureKind.ToolsUnsupported => NoTools(new WidgetException(
            $"The model \"{model}\" of \"{credentialName}\" can't call tools.",
            $"Pick one that can. On Ollama, {ModelWithTools} can: install it with: ollama pull {ModelWithTools}. Every current Claude model can too.")),
        ProviderFailureKind.Ollama => new WidgetException(
            $"Ollama couldn't answer: {failure.Detail}", "Check the model name, and that Ollama is up to date."),
        _ => new WidgetException(
            $"The model server of \"{credentialName}\" answered with an error ({failure.Status}).", failure.Advice ?? "Try again. If it keeps failing, check the server's logs."),
    };

    /// <summary>
    /// The mark a widget reads to know that the model can't call tools, so one that offered a tool of its own can ask
    /// again without it (the Hub's totals, DEC-175). The widgets know the same word: <c>CallLoop.NoToolsMark</c>.
    /// </summary>
    public const string NoToolsMark = "ToolsUnsupported";

    private static WidgetException NoTools(WidgetException exception)
    {
        exception.Data[NoToolsMark] = true;
        return exception;
    }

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

        if (Find<AnthropicApiException>(exception) is { } claude)
        {
            return ClassifyClaude(claude);
        }

        if (Find<ModelDoesNotSupportToolsException>(exception) is not null)
        {
            return new ProviderFailure(ProviderFailureKind.ToolsUnsupported);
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

    /// <summary>
    /// Classifies a failure of a call that offered tools. OpenAI-compatible servers have no code for a model without
    /// tools: each refuses the request in its own words, such as "does not support tools" or "tool use is not supported".
    /// A refusal that only mentions a tool, such as a schema it doesn't like, stays what it is.
    /// </summary>
    /// <param name="exception">What the provider threw.</param>
    /// <param name="failure">What <see cref="Classify"/> made of it.</param>
    /// <returns>The failure to report.</returns>
    public static ProviderFailure WithTools(Exception exception, ProviderFailure failure) =>
        failure.Status is 400 or 404 or 422
        && exception is ClientResultException && NoTools().IsMatch(exception.Message.AsSpan(0, Math.Min(exception.Message.Length, 2_000)))
            ? new ProviderFailure(ProviderFailureKind.ToolsUnsupported)
            : failure;

    [GeneratedRegex(@"(support|enabl|allow)\w*\W+(\w+\W+){0,3}(tool|function)|(tool|function)s?\W+(\w+\W+){0,2}(not|n't|un)\W*(\w+\W+)?(support|enabl|allow|available)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1_000)]
    private static partial Regex NoTools();

    // By status and code, never by the words of the message, which can change.
    private static ProviderFailure ClassifyClaude(AnthropicApiException exception)
    {
        var status = (int)exception.StatusCode;
        var (type, code, message) = ReadError(exception.ResponseBody);
        return status switch
        {
            402 => new ProviderFailure(ProviderFailureKind.OutOfCredit, status),
            _ when type == "billing_error" || code == "enforced_spend_limit_reached" => new ProviderFailure(ProviderFailureKind.OutOfCredit, status),
            401 or 403 => new ProviderFailure(ProviderFailureKind.Refused, status),
            404 => new ProviderFailure(
                ProviderFailureKind.NotFound, status, Advice: "Check the model name in the widget, such as claude-opus-5-6, and that your Anthropic account may use that model."),
            429 or 503 or 529 => new ProviderFailure(ProviderFailureKind.Busy, status),
            400 or 413 or 422 when message is not null => new ProviderFailure(ProviderFailureKind.Rejected, status, message),
            _ => new ProviderFailure(ProviderFailureKind.ServerError, status, Advice: "Try again in a minute. status.anthropic.com says whether Claude has a problem."),
        };
    }

    // Claude's error shape: {"error": {"type", "message", "details": {"error_code"}}}. A gateway may answer anything else.
    private static (string? Type, string? Code, string? Message) ReadError(string? body)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return default;
            }

            var code = error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object ? Text(details, "error_code") : null;
            // The credential's own key is out of the body already (ClaudeRequestHandler); this masks anything else like one.
            return (Text(error, "type"), code, OneLine(SecretText.Redact(Text(error, "message") ?? string.Empty, [])));
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? OneLine(string? text)
    {
        var line = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length <= MaxDetail ? line : line[..MaxDetail] + "…";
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
