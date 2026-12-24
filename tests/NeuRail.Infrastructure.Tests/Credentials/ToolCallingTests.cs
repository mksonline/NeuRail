using System.Text.Json.Nodes;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared.ModelCalls;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// Tool calls on the wire format of each provider (R7.3, DEC-139): the same conversation, against a fake server that
/// speaks as Claude, Ollama or an OpenAI-compatible server does. No test calls a real model.
/// </summary>
public sealed class ToolCallingTests : IAsyncLifetime
{
    private const string ClaudeThinking = """{"type":"thinking","thinking":"","signature":"signed-by-claude"}""";
    private const string ClaudeCall = """{"type":"tool_use","id":"toolu_1","name":"find_order","input":{"id":"42"}}""";
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData("claude")]
    [InlineData("ollama")]
    [InlineData("openai-compatible")]
    public async Task Conversation_OneCallThenAnAnswer_IsTheSameOnEveryProvider(string kind)
    {
        await using var server = await ScriptAsync(kind, Call(kind), Text(kind, "It ships today."));
        var tool = new FakeCallable("find_order", new ModelCallResult("shipped: no"));
        var conversation = new CallingConversation(await SetupAsync(kind, server), [new(ChatRole.User, "Where is order 42?")], [tool]);

        var turn = await conversation.AskAsync(mayCall: true, Token);
        var call = Assert.Single(turn.Calls);
        conversation.Answer([await call.RunAsync(Token)]);
        var answer = await conversation.AskAsync(mayCall: true, Token);

        Assert.Null(call.Error);
        Assert.Equal("42", Assert.Single(tool.Calls)["id"]);
        Assert.Empty(answer.Calls);
        Assert.Equal("It ships today.", answer.Text);
        Assert.True(turn.Usage?.InputTokenCount > 0);
        var offered = Json(server, 0)["tools"]![0]!;
        var schema = kind == "claude" ? offered["input_schema"]! : offered["function"]!["parameters"]!;
        Assert.Contains("find_order", offered.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("Finds an order", offered.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("string", (string?)schema["properties"]!["id"]!["type"]);
        Assert.Equal("The order number", (string?)schema["properties"]!["id"]!["description"]);
        Assert.Equal("id", (string?)Assert.Single(schema["required"]!.AsArray()));
        Assert.Contains("shipped: no", Json(server, 1)["messages"]!.AsArray()[^1]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("ollama")]
    [InlineData("openai-compatible")]
    public async Task Conversation_CallThatFailed_TellsTheModel(string kind)
    {
        await using var server = await ScriptAsync(kind, Call(kind), Text(kind, "Sorry."));
        var conversation = new CallingConversation(
            await SetupAsync(kind, server), [new(ChatRole.User, "Where is order 42?")], [new FakeCallable("find_order", ModelCallResult.Error("The tool find_order failed."))]);

        var turn = await conversation.AskAsync(mayCall: true, Token);
        conversation.Answer([await Assert.Single(turn.Calls).RunAsync(Token)]);
        await conversation.AskAsync(mayCall: true, Token);

        var last = Json(server, 1)["messages"]!.AsArray()[^1]!;
        Assert.Contains("Error: The tool find_order failed.", last.ToJsonString(), StringComparison.Ordinal);
        if (kind == "claude")
        {
            Assert.True((bool?)last["content"]![0]!["is_error"]);
        }
    }

    // Claude refuses the next turn when anything before it changed: its signed thinking, the tools or the system prompt.
    [Fact]
    public async Task Claude_NextTurn_SendsTheEarlierOnesUnchanged()
    {
        await using var server = await ScriptAsync("claude", Call("claude"), Text("claude", "It ships today."));
        var conversation = new CallingConversation(
            await SetupAsync("claude", server), [new(ChatRole.User, "Where is order 42?")], [new FakeCallable("find_order", new ModelCallResult("no"))]);

        var turn = await conversation.AskAsync(mayCall: true, Token);
        conversation.Answer([await Assert.Single(turn.Calls).RunAsync(Token)]);
        await conversation.AskAsync(mayCall: false, Token);

        var (first, second) = (Json(server, 0), Json(server, 1));
        Assert.Equal(first["system"]!.ToJsonString(), second["system"]!.ToJsonString());
        Assert.Equal(first["tools"]!.ToJsonString(), second["tools"]!.ToJsonString());
        Assert.Equal(first["messages"]![0]!.ToJsonString(), second["messages"]![0]!.ToJsonString());
        var said = second["messages"]![1]!["content"]!.AsArray();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ClaudeThinking), said[0]), said[0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ClaudeCall), said[1]), said[1]!.ToJsonString());
        Assert.Equal("toolu_1", (string?)second["messages"]![2]!["content"]![0]!["tool_use_id"]);
        Assert.Equal(("auto", "none"), ((string?)first["tool_choice"]!["type"], (string?)second["tool_choice"]!["type"]));
    }

    [Fact]
    public async Task OpenAI_LastAnswer_KeepsTheToolsAndForbidsThem()
    {
        await using var server = await ScriptAsync("openai-compatible", Text("openai-compatible", "Done."));
        var conversation = new CallingConversation(
            await SetupAsync("openai-compatible", server), [new(ChatRole.User, "Hi")], [new FakeCallable("find_order", new ModelCallResult("no"))]);

        await conversation.AskAsync(mayCall: false, Token);

        Assert.Single(Json(server, 0)["tools"]!.AsArray());
        Assert.Equal("none", (string?)Json(server, 0)["tool_choice"]);
    }

    [Theory]
    [InlineData("claude", "max_tokens")]
    [InlineData("claude", "refusal")]
    [InlineData("claude", "schema_enforcement_failed")]
    [InlineData("ollama", "length")]
    [InlineData("openai-compatible", "length")]
    [InlineData("openai-compatible", "content_filter")]
    public async Task Conversation_AnswerCutOff_RunsNoCallOfIt(string kind, string reason)
    {
        await using var server = await ScriptAsync(kind, Call(kind, reason));
        var tool = new FakeCallable("find_order", new ModelCallResult("no"));
        var conversation = new CallingConversation(await SetupAsync(kind, server), [new(ChatRole.User, "Where is order 42?")], [tool]);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => conversation.AskAsync(mayCall: true, Token));

        Assert.Contains("nothing it asked for ran", exception.Message, StringComparison.Ordinal);
        Assert.Empty(tool.Calls);
    }

    [Theory]
    [InlineData("ollama", 400, """{"error":"registry.ollama.ai/library/llama3.2:1b does not support tools"}""")]
    [InlineData("openai-compatible", 400, """{"error":{"message":"This model does not support tools","type":"invalid_request_error"}}""")]
    public async Task Conversation_ModelThatCantCallTools_SaysSoAndNamesOneThatCan(string kind, int status, string body)
    {
        await using var server = await ScriptAsync(kind, FakeModelServer.Json(status, body));
        var conversation = new CallingConversation(
            await SetupAsync(kind, server), [new(ChatRole.User, "Hi")], [new FakeCallable("find_order", new ModelCallResult("no"))]);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => conversation.AskAsync(mayCall: true, Token));

        Assert.Equal("The model \"some-model\" of \"Model\" can't call tools.", exception.Message);
        Assert.Contains("qwen3:4b", exception.Recommendation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, "Invalid schema for tool find_order: properties is missing")]
    [InlineData(500, "This model does not support tools")]
    public async Task OpenAI_AnotherErrorThatNamesATool_StaysWhatItIs(int status, string message)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost(
            "/v1/chat/completions", () => FakeModelServer.Json(status, $$$"""{"error":{"message":"{{{message}}}","type":"error"}}""")));
        var conversation = new CallingConversation(
            await SetupAsync("openai-compatible", server), [new(ChatRole.User, "Hi")], [new FakeCallable("find_order", new ModelCallResult("no"))]);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => conversation.AskAsync(mayCall: true, Token));

        Assert.Contains($"({status})", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAI_ArgumentsThatArentJson_GoBackAsAnError()
    {
        await using var server = await ScriptAsync("openai-compatible", OpenAI("""{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"find_order","arguments":"{\"id\": 4"}}]}""", "tool_calls"));
        var tool = new FakeCallable("find_order", new ModelCallResult("no"));
        var conversation = new CallingConversation(await SetupAsync("openai-compatible", server), [new(ChatRole.User, "Hi")], [tool]);

        var turn = await conversation.AskAsync(mayCall: true, Token);

        Assert.True((await Assert.Single(turn.Calls).RunAsync(Token)).Failed);
        Assert.Empty(tool.Calls);
    }

    private static IResult Call(string kind, string? reason = null) => kind switch
    {
        "claude" => Json(ClaudeWire.Message($"{ClaudeThinking},{ClaudeCall}", reason ?? "tool_use")),
        "ollama" => Ollama("""{"role":"assistant","content":"","tool_calls":[{"function":{"name":"find_order","arguments":{"id":"42"}}}]}""", reason ?? "stop"),
        _ => OpenAI("""{"role":"assistant","content":null,"tool_calls":[{"id":"call_1","type":"function","function":{"name":"find_order","arguments":"{\"id\":\"42\"}"}}]}""", reason ?? "tool_calls"),
    };

    private static IResult Text(string kind, string text) => kind switch
    {
        "claude" => Json(ClaudeWire.Message(ClaudeWire.Text(text))),
        "ollama" => Ollama($$"""{"role":"assistant","content":"{{text}}"}""", "stop"),
        _ => OpenAI($$"""{"role":"assistant","content":"{{text}}"}""", "stop"),
    };

    private static IResult Ollama(string message, string reason) => Results.Text(
        $$"""{"model":"some-model","created_at":"2026-12-24T10:00:00Z","message":{{message}},"done":true,"done_reason":"{{reason}}","prompt_eval_count":10,"eval_count":7}""" + "\n", "application/x-ndjson");

    private static IResult OpenAI(string message, string reason) => Json(
        $$$"""{"id":"chatcmpl-1","object":"chat.completion","created":1763805600,"model":"some-model","choices":[{"index":0,"message":{{{message}}},"finish_reason":"{{{reason}}}"}],"usage":{"prompt_tokens":10,"completion_tokens":7,"total_tokens":17}}""");

    private static IResult Json(string json) => FakeModelServer.Json(200, json);

    private static JsonNode Json(FakeModelServer server, int request) => JsonNode.Parse(server.Requests.ElementAt(request).Body)!;

    // Answers with the given replies, in order, at each provider's own path.
    private static Task<FakeModelServer> ScriptAsync(string kind, params IResult[] replies)
    {
        var next = new Queue<IResult>(replies);
        return FakeModelServer.StartAsync(app => app.MapPost(
            kind switch { "claude" => "/v1/messages", "ollama" => "/api/chat", _ => "/v1/chat/completions" }, () => next.Dequeue()));
    }

    // Through the provider widgets use, with the errors it translates.
    private async Task<ModelSetup> SetupAsync(string kind, FakeModelServer server)
    {
        var address = kind == "openai-compatible" ? $"{server.BaseUrl}v1" : server.BaseUrl.ToString();
        await using (var scope = _host.CreateScope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<CredentialService>().CreateAsync(
                new CredentialInput(
                    "Model", kind, new Dictionary<string, string?> { ["baseUrl"] = address },
                    kind == "ollama" ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["apiKey"] = "made-up-key" }),
                new AuditActor("user-1"), Token);
            Assert.Empty(saved.Problems);
        }

        var run = _host.CreateScope();
        var chat = await run.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Model"), Token);
        return new ModelSetup(chat, new ChatOptions { ModelId = "some-model", Temperature = 0.7f }, "Be brief.");
    }

    private sealed class FakeCallable(string name, ModelCallResult result) : IModelCallable
    {
        public List<IReadOnlyDictionary<string, string>> Calls { get; } = [];

        public string Name => name;

        public string Description => "Finds an order";

        public IReadOnlyList<ToolInput> Inputs => [new("id", "The order number")];

        public bool OnlyReads => true;

        public bool MayUseNetwork => false;

        public Task<ModelCallResult> CallAsync(IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
        {
            Calls.Add(inputs);
            return Task.FromResult(result);
        }
    }
}
