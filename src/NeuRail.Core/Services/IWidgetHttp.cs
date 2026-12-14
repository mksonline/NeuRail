namespace NeuRail.Core.Services;

/// <summary>
/// The HTTP service the host brokers for widgets (R1.57): every request goes through the outbound request guard
/// (SSRF rules), with the host's limits on time and response size. Widgets use it instead of creating HTTP clients.
/// </summary>
public interface IWidgetHttp
{
    /// <summary>Sends a request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The response, whatever its status code.</returns>
    /// <exception cref="Widgets.WidgetException">
    /// The guard refused the address, a header isn't valid (one with a line break, say), the server can't be reached, the
    /// request took too long or the response is too large.
    /// </exception>
    Task<WidgetHttpResponse> SendAsync(WidgetHttpRequest request, CancellationToken cancellationToken);
}

/// <summary>A request a widget sends through <see cref="IWidgetHttp"/>.</summary>
public sealed record WidgetHttpRequest
{
    /// <summary>The method, such as <c>GET</c> or <c>POST</c>.</summary>
    public string Method { get; init; } = "GET";

    /// <summary>The absolute <c>http</c> or <c>https</c> address.</summary>
    public required Uri Url { get; init; }

    /// <summary>The headers to send. Values with a line break are refused.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>The body, sent as UTF-8 text, or <see langword="null"/> for none.</summary>
    public string? Body { get; init; }

    /// <summary>The body's media type; <c>application/json</c> unless set.</summary>
    public string ContentType { get; init; } = "application/json";

    /// <inheritdoc/>
    public override string ToString() => $"{Method} {Url.GetLeftPart(UriPartial.Path)}"; // never the headers: they may hold a key
}

/// <summary>The response to a <see cref="WidgetHttpRequest"/>.</summary>
/// <param name="StatusCode">The HTTP status code.</param>
/// <param name="Body">The body as text.</param>
/// <param name="ContentType">The body's media type, if the server sent one.</param>
public sealed record WidgetHttpResponse(int StatusCode, string Body, string? ContentType)
{
    /// <summary>Whether the status code is 200 to 299.</summary>
    public bool IsSuccess => StatusCode is >= 200 and <= 299;
}
