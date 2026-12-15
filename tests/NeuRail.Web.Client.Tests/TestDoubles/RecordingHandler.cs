using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>An HTTP handler that records each request and answers with whatever the test sets; no network.</summary>
public sealed class RecordingHandler : HttpMessageHandler
{
    /// <summary>The requests received, in order.</summary>
    public List<RecordedRequest> Requests { get; } = [];

    /// <summary>The answer to each request; 204 No Content by default.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NoContent);

    /// <summary>A JSON answer, serialized the way ASP.NET Core does.</summary>
    /// <param name="value">The body.</param>
    /// <param name="status">The status.</param>
    /// <returns>The answer.</returns>
    public static HttpResponseMessage Json(object? value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(value, options: JsonSerializerOptions.Web) };

    /// <summary>An answer with a raw body.</summary>
    /// <param name="body">The body.</param>
    /// <param name="status">The status.</param>
    /// <param name="mediaType">The content type.</param>
    /// <returns>The answer.</returns>
    public static HttpResponseMessage Text(string body, HttpStatusCode status, string mediaType = "application/json") =>
        new(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, mediaType) };

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var token = request.Headers.TryGetValues("X-XSRF-TOKEN", out var values) ? values.Single() : null;
        Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.PathAndQuery, body, token));
        return Respond(request);
    }
}

/// <summary>A request as the handler saw it.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="PathAndQuery">The path and query.</param>
/// <param name="Body">The body as text, if any.</param>
/// <param name="AntiforgeryToken">The antiforgery header, if sent.</param>
public sealed record RecordedRequest(HttpMethod Method, string PathAndQuery, string? Body, string? AntiforgeryToken);
