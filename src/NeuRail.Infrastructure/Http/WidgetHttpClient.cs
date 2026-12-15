using System.Net.Http.Headers;
using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Network;

namespace NeuRail.Infrastructure.Http;

/// <summary>
/// The HTTP service widgets get (<see cref="IWidgetHttp"/>, R1.57): requests go through the outbound request guard's
/// client, header values with a line break are refused (so a key with CR/LF can't split a header), headers the connection
/// owns are refused (<c>Host</c> would send the request, and a key bound to the address's host, to another server), and the response is
/// read up to <see cref="MaxResponseCharacters"/>.
/// </summary>
public sealed class WidgetHttpClient(IHttpClientFactory httpClients, OutboundRequestGuard guard) : IWidgetHttp
{
    /// <summary>The longest response body read, in characters.</summary>
    public const int MaxResponseCharacters = 1_000_000;

    private static readonly HashSet<string> Methods = new(StringComparer.Ordinal) { "GET", "POST", "PUT", "PATCH", "DELETE" };

    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Connection", "Keep-Alive", "Transfer-Encoding", "TE", "Trailer", "Upgrade", "Expect",
    };

    /// <inheritdoc/>
    public async Task<WidgetHttpResponse> SendAsync(WidgetHttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Methods.Contains(request.Method))
        {
            throw new WidgetException($"{request.Method} isn't a method HTTP Request can use.", "Use GET, POST, PUT, PATCH or DELETE.");
        }

        if (!guard.TryCheckUrl(request.Url.ToString(), out var url, out var problem))
        {
            throw new WidgetException(problem, "Use a public https address, or ask whoever runs this NeuRail server about the outbound rules.");
        }

        using var message = new HttpRequestMessage(new HttpMethod(request.Method), url);
        foreach (var (name, value) in request.Headers)
        {
            if (value.AsSpan().IndexOfAny('\r', '\n') >= 0 || name.AsSpan().IndexOfAny('\r', '\n') >= 0)
            {
                throw new WidgetException($"The header {Safe(name)} has a line break, which a header can't hold.", "Remove the line break; if it comes from an API key, replace the key's value.");
            }

            if (IsReserved(name))
            {
                throw new WidgetException(
                    $"{Safe(name)} can't be set by a widget: the connection sets it.",
                    "Remove the header; to call another server, change the address instead.");
            }

            if (!message.Headers.TryAddWithoutValidation(name, value))
            {
                throw new WidgetException($"{Safe(name)} can't be sent as a header.", "Check the header's name.");
            }
        }

        if (request.Body is not null)
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8);
            message.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
                ? type
                : throw new WidgetException($"{Safe(request.ContentType)} isn't a media type.", "Use a type such as application/json.");
        }

        var client = httpClients.CreateClient(OutboundRequestGuard.HttpClientName);
        try
        {
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var body = await ReadAsync(response.Content, cancellationToken).ConfigureAwait(false);
            return new WidgetHttpResponse((int)response.StatusCode, body, response.Content.Headers.ContentType?.MediaType);
        }
        catch (OutboundRequestBlockedException exception)
        {
            throw new WidgetException(exception.Message, "Use a public address, or ask whoever runs this NeuRail server about the outbound rules.");
        }
        catch (HttpRequestException)
        {
            throw new WidgetException($"{url.Host} couldn't be reached.", "Check the address and that the server is up.");
        }
    }

    private static async Task<string> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var buffer = new char[MaxResponseCharacters + 1];
        var read = 0;
        int count;
        while (read < buffer.Length && (count = await reader.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false)) > 0)
        {
            read += count;
        }

        return read > MaxResponseCharacters
            ? throw new WidgetException(
                $"The response is longer than {MaxResponseCharacters:N0} characters.", "Ask the server for less, for example with paging or a filter.")
            : new string(buffer, 0, read);
    }

    // Host would move TLS (SNI and the certificate check) and routing to another server while the guard and the key's
    // host binding checked the address's host; the others belong to the connection, not to the request.
    private static bool IsReserved(string name) =>
        ReservedHeaders.Contains(name.Trim()) || name.TrimStart().StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase);

    private static string Safe(string text) => text.Length > 40 ? text[..40] + "…" : text.ReplaceLineEndings(" ");
}
