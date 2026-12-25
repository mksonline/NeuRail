using System.Buffers;
using System.Net.ServerSentEvents;
using System.Text.Json;
using NeuRail.Core.Runs;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace NeuRail.Web.Api;

/// <summary>
/// A run's events as server-sent events (DEC-009, R8.14), one JSON event per <c>data:</c> line with its position as
/// <c>id:</c>. Unlike the framework's result it starts the response before the first event: a run that waits its turn
/// (R8.17) has none for a while, and its starter must still get the run's id and what it waits for from the headers.
/// </summary>
/// <param name="events">The events to send.</param>
internal sealed class RunStreamResult(IAsyncEnumerable<SseItem<RunEvent>> events) : IResult
{
    /// <inheritdoc />
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var response = httpContext.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache,no-store";
        response.Headers.Pragma = "no-cache";
        response.Headers.ContentEncoding = "identity";
        httpContext.Features.GetRequiredFeature<IHttpResponseBodyFeature>().DisableBuffering();

        // The headers go out now, whenever the first event comes. A flush of the body, not StartAsync: it starts the
        // response the way every later write goes on with it.
        await response.Body.FlushAsync(httpContext.RequestAborted);

        var type = (httpContext.RequestServices.GetService<IOptions<JsonOptions>>()?.Value ?? new JsonOptions()).SerializerOptions.GetTypeInfo(typeof(RunEvent));
        await SseFormatter.WriteAsync(events, response.Body, Format, httpContext.RequestAborted);

        void Format(SseItem<RunEvent> item, IBufferWriter<byte> writer)
        {
            using var json = new Utf8JsonWriter(writer);
            JsonSerializer.Serialize(json, item.Data, type);
        }
    }
}
