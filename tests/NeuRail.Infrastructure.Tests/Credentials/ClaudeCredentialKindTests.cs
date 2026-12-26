using System.Text.Json;
using Anthropic;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Network;
using NeuRail.TestKit;
using NeuRail.Widgets.Data;
using NeuRail.Widgets.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>The Claude kind (R7.1, R7.2, DEC-137), run against a fake Claude on 127.0.0.1; no test calls the real one.</summary>
public sealed class ClaudeCredentialKindTests : IAsyncLifetime
{
    // Made up for these tests.
    private const string OwnKey = "own-key-of-the-credential";
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ICredentialKind Claude => _host.Services.GetRequiredService<CredentialKindRegistry>().Find("claude")!;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Fields_AreAnthropicsAddressAndASecretKey()
    {
        Assert.Equal(
            [("baseUrl", true, false, "https://api.anthropic.com"), ("apiKey", true, true, null)],
            Claude.Fields.Select(field => (field.Id, field.Required, field.Secret, field.DefaultValue)));
        Assert.False(Claude.TakesTemperature);
    }

    [Theory]
    [InlineData("https://api.anthropic.com", false, true)]
    [InlineData("https://gateway.example.com", false, true)]
    [InlineData("http://127.0.0.1:8099", true, true)]
    [InlineData("http://api.anthropic.com", false, false)]
    [InlineData("http://169.254.169.254", false, false)]
    public void BaseUrl_FollowsTheRulesOfEveryProvider(string baseUrl, bool local, bool valid)
    {
        Assert.Equal(local, Claude.IsLocal(Values(baseUrl)));
        Assert.Equal(valid, !Claude.Validate(Values(baseUrl)).Any());
    }

    // The trap is armed: without NeuRail's settings, the library does use what it finds on the server.
    [Fact]
    public async Task Library_LeftAlone_UsesTheEnvironment()
    {
        await using var server = await ModelsAsync();
        using var http = new HttpClient();
        using var client = new AnthropicClient { BaseUrl = Address(server), HttpClient = http };

        await client.Models.List(cancellationToken: Token);

        Assert.Contains(Assert.Single(server.Requests).Headers.Values, value => value.Contains(ClaudeEnvironment.Marker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_WorkingKey_Passes_WithItsOwnKeyAndNothingOfTheServers()
    {
        await using var server = await ModelsAsync();

        var result = await Claude.TestAsync(Values(Address(server)), Token);

        Assert.True(result.Succeeded, result.Message);
        AssertOwnKeyOnly(Assert.Single(server.Requests));
    }

    [Fact]
    public async Task Chat_Always_SendsItsOwnKeyAndNothingOfTheServers()
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));

        var reply = await ChatAsync(server);

        Assert.Equal("Hello", reply.Text);
        var request = Assert.Single(server.Requests);
        Assert.Equal("/v1/messages", request.Path);
        AssertOwnKeyOnly(request);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Chat_NoKey_RefusesInsteadOfLookingForOne(string? key)
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));

        var exception = Assert.Throws<WidgetException>(() => Claude.CreateChatClient(Values(Address(server), key)));

        Assert.Equal("This Claude assistant has no API key.", exception.Message);
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData(401, "authentication_error", "invalid key", "refused the credential")]
    [InlineData(402, "billing_error", "no credit", "no credit left")]
    [InlineData(400, "billing_error", "no credit", "no credit left")]
    [InlineData(429, "rate_limit_error", "slow down", "busy")]
    [InlineData(529, "overloaded_error", "overloaded", "busy")]
    [InlineData(400, "invalid_request_error", "something is wrong", "something is wrong")]
    [InlineData(500, "api_error", "boom", "500")]
    public async Task Test_Refused_SaysWhatToDo(int status, string type, string message, string expected)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(status, ClaudeWire.Error(type, message))));

        var result = await Claude.TestAsync(Values(Address(server)), Token);

        Assert.False(result.Succeeded);
        Assert.Contains(expected, $"{result.Message} {result.Recommendation}", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OwnKey, $"{result.Message} {result.Recommendation}", StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(result.Recommendation));
        Assert.Single(server.Requests);
    }

    // A gateway that repeats the key it was sent, as it is and as JSON escapes it.
    [Fact]
    public async Task Error_ThatRepeatsTheKey_IsShownWithoutIt()
    {
        const string key = "odd+key&of'a-gateway";
        var body = JsonSerializer.Serialize(new { error = new { type = "invalid_request_error", message = $"bad token {key}, or sk-abcdefghijklmnop1234" } });
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        await using var server = await FakeModelServer.StartAsync(app =>
        {
            app.MapGet("/v1/models", () => FakeModelServer.Json(400, body));
            app.MapPost("/v1/messages", () => FakeModelServer.Json(400, body.Replace(JsonEncodedText.Encode(key).ToString(), key, StringComparison.Ordinal)));
        });

        var test = await Claude.TestAsync(Values(Address(server), key), Token);
        using var client = Claude.CreateChatClient(Values(Address(server), key));
        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("Hi", new ChatOptions { ModelId = "m" }, Token));

        Assert.Contains("bad token [redacted], or [redacted]", test.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key, thrown.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chat_WidgetAsksForTheRawClient_NeverGetsIt()
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));
        var asked = false;

        await ChatAsync(server, new ChatOptions
        {
            ModelId = "claude-opus-5-6",
            RawRepresentationFactory = _ =>
            {
                asked = true;
                return null;
            },
        });

        Assert.False(asked);
    }

    [Theory]
    [InlineData("half\nhalf")]
    [InlineData("half\u200Bhalf")]
    public void Validate_KeyThatCantBeSent_IsAProblemAtTheKey(string key) =>
        Assert.Equal("apiKey", Assert.Single(Claude.Validate(Values("https://api.anthropic.com", key))).Field);

    // The address is checked when the call is made too, not only when the credential is saved.
    [Fact]
    public async Task Chat_AddressTheGuardBlocks_IsRefusedAtTheCall()
    {
        using var client = Claude.CreateChatClient(Values("http://169.254.169.254"));

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("Hi", new ChatOptions { ModelId = "m" }, Token));

        Assert.NotNull(ProviderErrors.Find<OutboundRequestBlockedException>(thrown));
    }

    [Fact]
    public async Task Hub_OnClaude_AnswersItsBriefWithoutAChangeToTheWidget()
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));
        using var client = Claude.CreateChatClient(Values(Address(server)));
        var agent = TestAgents.On("Claude", "claude-opus-5-6") with { Instructions = "Be brief." };
        var harness = new WidgetTestHarness<HubWidget>(null, services => services.AddSingleton<IChatClientProvider>(new OneClient(client)))
            .WithAgent(agent).WithInput(w => w.Agent, agent).WithInput(w => w.Brief, "Hi");

        // Its Answer is what is taken; its Table output (R10.19) is for a Hub with tables.
        harness.Context.LinkedOutputs = new HashSet<string> { "hub", "answer" };

        await harness.RunAsync(Token);

        Assert.Equal("Hello", harness.Output(w => w.Answer)!.Text);
        Assert.Contains("Be brief.", Assert.Single(server.Requests).Body, StringComparison.Ordinal);
    }

    // Data (Extract until its version 2) asks for JSON without a schema, and sends the model's own answer back when it asks again (R7.2).
    [Fact]
    public async Task Extract_OnClaude_AsksAgainAndGivesTheRow()
    {
        var replies = new Queue<string>(["""{"rows":[{"client":{"value":"Acme","line":9}}]}""", """{"rows":[{"client":{"value":"Acme","line":1}}]}"""]);
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/messages", () => FakeModelServer.Json(200, ClaudeWire.Message(ClaudeWire.Text(replies.Dequeue())))));
        using var client = Claude.CreateChatClient(Values(Address(server)));
        var harness = new WidgetTestHarness<ExtractWidget>(
            w => w.Fields = new Dictionary<string, string> { ["client"] = "text: the client" },
            services => services.AddSingleton<IChatClientProvider>(new OneClient(client)))
            .WithAgent(TestAgents.On("Claude", "claude-opus-5-6")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.Documents, [new Document("a.md", "Client: Acme")]);

        await harness.RunAsync(Token);

        Assert.Equal(["a.md", "Acme"], harness.Output(w => w.Table)!.Rows.Single());
        Assert.Equal(2, server.Requests.Count);
        Assert.All(server.Requests, AssertSpeaksClaude);
        Assert.Equal(["user", "assistant", "user"], Roles(server.Requests.Last()));
    }

    // A Hub's agent rewrites a follow-up first, then answers with the turns before it (R7.2).
    [Fact]
    public async Task Conversation_OnClaude_AnswersAFollowUpWithItsSource()
    {
        var replies = new Queue<string>(["What is Acme worth?", "Acme is worth 10,000 [1]."]);
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/messages", () => FakeModelServer.Json(200, ClaudeWire.Message(ClaudeWire.Text(replies.Dequeue())))));
        using var client = Claude.CreateChatClient(Values(Address(server)));
        var harness = new WidgetTestHarness<ConversationWidget>(
            null,
            services => services.AddSingleton<IChatClientProvider>(new OneClient(client)).AddSingleton<IKnowledgeSearch>(new OnePassage()).AddSingleton<IChatSession>(new FollowUp()))
            .WithAgent(TestAgents.On("Claude", "claude-opus-5-6"))
            .WithInput(w => w.Hub, new HubValue { Agent = "Agent", Knowledge = [new Knowledge("Contracts", string.Empty, [])] });

        await harness.RunAsync(Token);

        // A message from the Chat tab is answered there; it goes on only with Use this (R10.12).
        Assert.Null(harness.Output(w => w.Answer));
        var answer = Assert.IsType<Answer>(Assert.Single(harness.Published).Value);
        Assert.Equal(("Acme is worth 10,000 [1].", 1), (answer.Text, answer.Citations.Count));
        Assert.All(server.Requests, AssertSpeaksClaude);
        Assert.Equal(["user", "assistant", "user"], Roles(server.Requests.Last()));
    }

    [Fact]
    public async Task Test_NotClaude_Fails()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => Results.Content("<html>A router</html>", "text/html")));

        Assert.False((await Claude.TestAsync(Values(Address(server)), Token)).Succeeded);
    }

    [Theory]
    [InlineData(401, "authentication_error", "refused the key of \"Claude\"", "under Credentials")]
    [InlineData(404, "not_found_error", "The model \"claude-x\" isn't available", "claude-opus-5-6")]
    [InlineData(402, "billing_error", "no credit left", "Add credit")]
    [InlineData(400, "invalid_request_error", "didn't accept the request: a b", "Check the model name")]
    public async Task Provider_ErrorInARun_SaysWhatToDo(int status, string type, string message, string advice)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/messages", () => FakeModelServer.Json(status, ClaudeWire.Error(type, "a\n b"))));
        await using var scope = _host.CreateScope();
        await _host.AddAssistantAsync("Claude", "claude", $$"""{"baseUrl":"{{Address(server)}}"}""", OwnKey);

        var client = await scope.ServiceProvider.GetRequiredService<IChatClientProvider>().GetAsync(new CredentialRef("Claude"), Token);
        var exception = await Assert.ThrowsAsync<WidgetException>(() => client.GetResponseAsync("Hi", new ChatOptions { ModelId = "claude-x" }, Token));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        Assert.Contains(advice, exception.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chat_Usage_CountsCachedInput()
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));

        var usage = (await ChatAsync(server)).Usage!;

        Assert.Equal((17L, 7L), (usage.InputTokenCount, usage.OutputTokenCount));
    }

    [Theory]
    [InlineData(null, 16_000)]
    [InlineData(200, 8_200)]
    [InlineData(10_000, 16_000)]
    [InlineData(32_000, 32_000)]
    public async Task Chat_Request_HasNoTemperatureAndRoomForThinking(int? asked, int sent)
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Hello")));
        var options = new ChatOptions { ModelId = "claude-opus-5-6", Temperature = 0.2f, TopP = 0.5f, TopK = 3, MaxOutputTokens = asked };

        await ChatAsync(server, options);

        var body = JsonDocument.Parse(Assert.Single(server.Requests).Body).RootElement;
        Assert.Equal(sent, body.GetProperty("max_tokens").GetInt32());
        Assert.All(["temperature", "top_p", "top_k"], name => Assert.False(body.TryGetProperty(name, out _), name));
        Assert.Equal(0.2f, options.Temperature);
    }

    [Theory]
    [InlineData("max_tokens", "cut off after 16,000 tokens")]
    [InlineData("model_context_window_exceeded", "cut off")]
    [InlineData("refusal", "declined to answer")]
    [InlineData("schema_enforcement_failed", "stopped before its answer was complete")]
    public async Task Chat_AnswerNotWhole_FailsAndStillCountsItsTokens(string stopReason, string expected)
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Half an ans"), stopReason));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => ChatAsync(server));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        Assert.Equal(7, Assert.IsType<UsageDetails>(exception.Data[nameof(UsageDetails)]).OutputTokenCount);
    }

    [Fact]
    public async Task Stream_AnswerNotWhole_FailsToo()
    {
        await using var server = await AnswerAsync(ClaudeWire.Message(ClaudeWire.Text("Half an ans"), "max_tokens"));
        using var client = Claude.CreateChatClient(Values(Address(server)));

        await Assert.ThrowsAsync<WidgetException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync("Hi", new ChatOptions { ModelId = "claude-opus-5-6" }, Token))
            {
                Assert.Fail($"Nothing should come through: {update.Text}");
            }
        });
    }

    [Fact]
    public void Embeddings_AreRefusedWithAReason() =>
        Assert.Throws<WidgetException>(() => Claude.CreateEmbeddingGenerator(Values("https://api.anthropic.com")));

    private sealed class OneClient(IChatClient client) : IChatClientProvider
    {
        public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken) => Task.FromResult(client);
    }

    private sealed class OnePassage : IKnowledgeSearch
    {
        public Task<IReadOnlyList<KnowledgePassage>> SearchAsync(IReadOnlyList<Knowledge> sources, string question, int count, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<KnowledgePassage>>([new KnowledgePassage("Contracts", "acme.pdf", null, "Acme is worth 10,000.", 0.8)]);
    }

    private sealed class FollowUp : IChatSession
    {
        public string Message => "and its value?";

        public IReadOnlyList<ChatTurn> History => [new ChatTurn("Which end in 2027?", "Acme [1].")];
    }

    // What the version 2026-10-21 refuses isn't in the request, and the system prompt isn't a message.
    private static void AssertSpeaksClaude(FakeRequest request)
    {
        AssertOwnKeyOnly(request);
        var body = JsonDocument.Parse(request.Body).RootElement;
        Assert.All(new[] { "temperature", "top_p", "top_k", "tool_choice", "output_format", "output_config" }, name => Assert.False(body.TryGetProperty(name, out _), name));
        Assert.True(body.TryGetProperty("system", out _));
        Assert.DoesNotContain("system", Roles(request));
    }

    private static IEnumerable<string?> Roles(FakeRequest request) =>
        JsonDocument.Parse(request.Body).RootElement.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("role").GetString());

    private static void AssertOwnKeyOnly(FakeRequest request)
    {
        Assert.Equal($"Bearer {OwnKey}", request.Authorization);
        Assert.DoesNotContain("x-api-key", request.Headers.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(request.Headers, header => $"{header.Key} {header.Value}".Contains(ClaudeEnvironment.Marker, StringComparison.Ordinal));
        Assert.DoesNotContain(ClaudeEnvironment.Marker, request.Body, StringComparison.Ordinal);
        Assert.Equal(("2026-10-21", "NeuRail"), (request.Headers["anthropic-version"], request.Headers["User-Agent"]));
    }

    private static CredentialValues Values(string baseUrl, string? key = OwnKey) =>
        new(new Dictionary<string, string> { ["baseUrl"] = baseUrl }, key is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["apiKey"] = key });

    private static string Address(FakeModelServer server) => server.BaseUrl.ToString();

    private static Task<FakeModelServer> ModelsAsync() =>
        FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(200, """{"data":[],"has_more":false,"first_id":null,"last_id":null}""")));

    private static Task<FakeModelServer> AnswerAsync(string json) =>
        FakeModelServer.StartAsync(app => app.MapPost("/v1/messages", () => FakeModelServer.Json(200, json)));

    private async Task<ChatResponse> ChatAsync(FakeModelServer server, ChatOptions? options = null)
    {
        using var client = Claude.CreateChatClient(Values(Address(server)));
        return await client.GetResponseAsync("Hi", options ?? new ChatOptions { ModelId = "claude-opus-5-6" }, Token);
    }
}
