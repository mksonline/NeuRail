using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// A server on this computer that speaks the Claude API's own format, so the Claude demo runs through the real Claude
/// credential without a key. It behaves like a model that always does the obvious: it calls each tool it is offered
/// once, in the order offered, and then answers in words from what the tools said.
/// </summary>
internal sealed partial class PretendClaude : IAsyncDisposable
{
    private readonly WebApplication _app;

    private PretendClaude(WebApplication app) => _app = app;

    /// <summary>The address a Claude credential's base URL is set to.</summary>
    public string BaseUrl { get; private set; } = string.Empty;

    /// <summary>Every request it answered: the key it came with and its body.</summary>
    public ConcurrentQueue<(string? Key, JsonNode Body)> Requests { get; } = new();

    public static async Task<PretendClaude> StartAsync(CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var server = new PretendClaude(app);
        app.MapGet("/v1/models", () => Results.Content("""{"data":[],"has_more":false,"first_id":null,"last_id":null}""", "application/json"));
        app.MapPost("/v1/messages", async (HttpContext context) =>
        {
            var body = (await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted))!;
            // NeuRail sends the credential's key as a bearer token and no x-api-key (DEC-137).
            var key = context.Request.Headers.Authorization.FirstOrDefault() is { } bearer && bearer.StartsWith("Bearer ", StringComparison.Ordinal) ? bearer[7..] : null;
            server.Requests.Enqueue((key, body));
            return Results.Content(Reply(body), "application/json");
        });
        await app.StartAsync(cancellationToken);
        server.BaseUrl = app.Urls.Single();
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    /// <summary>The answer to one request: the next tool nobody called yet, or words once every tool was called.</summary>
    internal static string Reply(JsonNode request)
    {
        var messages = request["messages"]?.AsArray() ?? [];
        var asked = string.Join(' ', messages.Where(message => (string?)message?["role"] == "user").SelectMany(Texts));
        var called = Blocks(messages, "tool_use").Select(block => (string)block["name"]!).ToHashSet(StringComparer.Ordinal);
        var results = Blocks(messages, "tool_result").SelectMany(Texts).ToList();
        var next = (request["tools"]?.AsArray() ?? []).FirstOrDefault(tool => !called.Contains((string)tool!["name"]!));
        if (next is null)
        {
            var text = results.Count == 0
                ? $"Pretend Claude answers: {Short(asked)}"
                : $"Pretend Claude answers from {results.Count} result(s): {Short(results[^1])}";
            return Message(new JsonObject { ["type"] = "text", ["text"] = text }, "end_turn");
        }

        var number = Digits().Match(asked) is { Success: true } found ? found.Value : "1042";
        var input = new JsonObject();
        foreach (var (name, _) in next["input_schema"]?["properties"]?.AsObject() ?? [])
        {
            input[name] = name == "number" ? number : Short(results.Count == 0 ? asked : $"Order {number}: {results[^1]}");
        }

        return Message(new JsonObject { ["type"] = "tool_use", ["id"] = $"toolu_{called.Count + 1}", ["name"] = (string)next["name"]!, ["input"] = input }, "tool_use");
    }

    private static string Message(JsonObject block, string stopReason) => new JsonObject
    {
        ["id"] = "msg_pretend",
        ["type"] = "message",
        ["role"] = "assistant",
        ["model"] = "pretend-claude",
        ["content"] = new JsonArray(block),
        ["stop_reason"] = stopReason,
        ["stop_sequence"] = null,
        ["usage"] = new JsonObject { ["input_tokens"] = 40, ["output_tokens"] = 9 },
    }.ToJsonString();

    private static IEnumerable<JsonNode> Blocks(JsonArray messages, string type) => messages
        .Select(message => message?["content"])
        .OfType<JsonArray>()
        .SelectMany(content => content)
        .Where(block => (string?)block?["type"] == type)!;

    // The text of a message or of a tool's result: a string, or blocks of text.
    private static IEnumerable<string> Texts(JsonNode? node) => node?["content"] switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => [value.GetValue<string>()],
        JsonArray blocks => blocks.Where(block => (string?)block?["type"] == "text").Select(block => (string)block!["text"]!),
        _ => [],
    };

    private static string Short(string text) => text.Length > 200 ? text[..200] : text;

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex Digits();
}
