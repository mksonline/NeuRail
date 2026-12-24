using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tests;

/// <summary>A request the fake model server received.</summary>
internal sealed record FakeRequest(string Method, string Path, string? Authorization, string? Organization, string Body)
{
    /// <summary>Every header, by name.</summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
}

/// <summary>
/// A tiny model server on 127.0.0.1 (Kestrel), so the Ollama, OpenAI and Anthropic libraries run for real without leaving the machine.
/// </summary>
internal sealed class FakeModelServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeModelServer(WebApplication app) => _app = app;

    public Uri BaseUrl { get; private set; } = null!;

    public ConcurrentQueue<FakeRequest> Requests { get; } = new();

    public static async Task<FakeModelServer> StartAsync(Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var server = new FakeModelServer(app);
        app.Use(async (context, next) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync(context.RequestAborted);
            server.Requests.Enqueue(new FakeRequest(
                context.Request.Method,
                context.Request.Path.Value ?? string.Empty,
                context.Request.Headers.Authorization.FirstOrDefault(),
                context.Request.Headers["OpenAI-Organization"].FirstOrDefault(),
                body)
            {
                Headers = context.Request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            });
            await next(context);
        });
        map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        server.BaseUrl = new Uri(app.Urls.Single());
        return server;
    }

    /// <summary>Answers with a status and a JSON body.</summary>
    public static IResult Json(int status, string json) => Results.Content(json, "application/json", statusCode: status);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
