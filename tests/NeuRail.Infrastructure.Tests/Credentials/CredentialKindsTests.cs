using System.Net;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>The built-in kinds, run against fake model servers on 127.0.0.1.</summary>
public sealed class CredentialKindsTests : IAsyncLifetime
{
    private const string OllamaReply = """{"model":"llama3.2","created_at":"2026-11-22T10:00:00Z","message":{"role":"assistant","content":"Hello from Ollama"},"done":true,"done_reason":"stop"}""";
    private const string OpenAIReply = """{"id":"chatcmpl-1","object":"chat.completion","created":1763805600,"model":"gpt-test","choices":[{"index":0,"message":{"role":"assistant","content":"Hello from OpenAI"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":3,"total_tokens":4}}""";
    private const string OpenAIChunk = """{"id":"chatcmpl-1","object":"chat.completion.chunk","created":1763805600,"model":"gpt-test","choices":[{"index":0,"delta":{"role":"assistant","content":"Hi"},"finish_reason":null}]}""";

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private CredentialKindRegistry Kinds => _host.Services.GetRequiredService<CredentialKindRegistry>();

    public async ValueTask InitializeAsync() =>
        _host = await TestHost.StartAsync(services => services
            .AddSingleton<IHostResolver>(new FakeHostResolver(new() { ["evil.test"] = [IPAddress.Parse("169.254.169.254")] }))
            .Configure<NetworkOptions>(options => options.AllowedPrivateEndpoints.Add("host.docker.internal:11434")));

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public void Registry_BuiltInKinds_AreEchoOllamaOpenAICompatibleClaudeAndDatabase()
    {
        Assert.Equal(["echo", "ollama", "openai-compatible", "claude", "database"], Kinds.Kinds.Select(kind => kind.Id));
        Assert.Equal(["Echo (offline)", "Ollama", "OpenAI-compatible", "Claude (Anthropic)", "Database (SQLite, SQL Server)"], Kinds.Kinds.Select(kind => kind.Name));
    }

    [Fact]
    public async Task Echo_Always_IsLocalAndAnswersOffline()
    {
        var echo = Kinds.Find("echo")!;
        using var client = echo.CreateChatClient(CredentialValues.Empty);

        var reply = await client.GetResponseAsync("Hi", cancellationToken: Token);

        Assert.Empty(echo.Fields);
        Assert.True(echo.IsLocal(CredentialValues.Empty));
        Assert.Empty(echo.Validate(CredentialValues.Empty));
        Assert.Equal("ECHO: Hi", reply.Text);
        Assert.True((await echo.TestAsync(CredentialValues.Empty, Token)).Succeeded);
    }

    [Fact]
    public void Ollama_Fields_AreARequiredBaseUrlWithTheLocalDefault()
    {
        var field = Assert.Single(Kinds.Find("ollama")!.Fields);

        Assert.Equal(("baseUrl", true, false, "http://localhost:11434"), (field.Id, field.Required, field.Secret, field.DefaultValue));
    }

    [Theory]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://192.168.1.20:11434", true)]
    [InlineData("http://host.docker.internal:11434", true)]
    [InlineData("http://host.docker.internal:8080", false)]
    [InlineData("https://ollama.example.com", false)]
    [InlineData("http://ollama.localhost:11434", false)]
    public void Ollama_BaseUrl_IsLocalOnlyByItsAddressOrTheAllowedEndpoints(string baseUrl, bool local)
    {
        Assert.Equal(local, Kinds.Find("ollama")!.IsLocal(Values(baseUrl)));
    }

    [Theory]
    [InlineData("http://localhost:11434", true)]
    [InlineData("not a url", false)]
    [InlineData("http://169.254.169.254", false)]
    public void Validate_BaseUrl_GoesThroughTheGuard(string baseUrl, bool valid)
    {
        var problems = Kinds.Find("ollama")!.Validate(Values(baseUrl)).ToList();

        Assert.Equal(valid, problems.Count == 0);
        Assert.All(problems, problem => Assert.Equal("baseUrl", problem.Field));
    }

    [Theory]
    [InlineData("http://api.example.com/v1", "sk-test", false)]
    [InlineData("https://api.example.com/v1", "sk-test", true)]
    [InlineData("http://api.example.com/v1", null, true)]
    [InlineData("http://localhost:1234/v1", "sk-test", true)]
    [InlineData("http://192.168.1.20:1234/v1", "sk-test", true)]
    public void OpenAICompatible_ValidateSecretOverHttp_RefusedOnlyForAPublicHost(string baseUrl, string? apiKey, bool valid)
    {
        var problems = Kinds.Find("openai-compatible")!.Validate(Values(baseUrl, apiKey)).ToList();

        Assert.Equal(valid, problems.Count == 0);
        Assert.All(problems, problem =>
        {
            Assert.Equal("baseUrl", problem.Field);
            Assert.Contains("plain http to api.example.com", problem.Message, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("[{\"name\":\"llama3.2\"},{\"name\":\"qwen3\"}]", "2 model(s) installed")]
    [InlineData("[]", "No models are installed yet")]
    public async Task Ollama_Test_ReportsTheInstalledModels(string models, string expected)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/api/tags", () => FakeModelServer.Json(200, $$"""{"models":{{models}}}""")));

        var result = await Kinds.Find("ollama")!.TestAsync(Values(server.BaseUrl.ToString()), Token);

        Assert.True(result.Succeeded);
        Assert.Contains(expected, result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(401, "text/plain", "unauthorized", "The server refused the credential.")]
    [InlineData(500, "text/plain", "boom", "answered 500")]
    [InlineData(200, "text/html", "<html>Not Ollama</html>", "sent an answer NeuRail couldn't read")]
    public async Task Ollama_TestWrongServer_SaysWhatItAnswered(int status, string contentType, string body, string expected)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/api/tags", () => Results.Content(body, contentType, statusCode: status)));

        var result = await Kinds.Find("ollama")!.TestAsync(Values(server.BaseUrl.ToString()), Token);

        Assert.False(result.Succeeded);
        Assert.Contains(expected, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ollama_Chat_SendsThePromptToTheModel()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/api/chat", () => Results.Text(OllamaReply + "\n", "application/x-ndjson")));
        using var client = Kinds.Find("ollama")!.CreateChatClient(Values(server.BaseUrl.ToString()));

        var reply = await client.GetResponseAsync("Hello", new ChatOptions { ModelId = "llama3.2" }, Token);

        Assert.Equal("Hello from Ollama", reply.Text);
        Assert.Contains("\"model\":\"llama3.2\"", Assert.Single(server.Requests).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_NothingListening_SaysItCouldntReachTheServer()
    {
        var result = await Kinds.Find("ollama")!.TestAsync(Values($"http://127.0.0.1:{ClosedPort()}"), Token);

        Assert.False(result.Succeeded);
        Assert.StartsWith("Couldn't reach http://127.0.0.1:", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_HostResolvingToABlockedAddress_SaysItIsBlocked()
    {
        var result = await Kinds.Find("ollama")!.TestAsync(Values("http://evil.test:11434"), Token);

        Assert.False(result.Succeeded);
        Assert.Contains("evil.test", result.Message, StringComparison.Ordinal);
        Assert.Equal("Use another address in the credential, or ask an administrator whether this server may reach private network addresses.", result.Recommendation);
    }

    [Fact]
    public async Task Test_ServerTooSlow_TimesOutAfterFifteenSeconds()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/api/tags", async (HttpContext context) =>
        {
            await Task.Delay(Timeout.Infinite, context.RequestAborted);
            return Results.Ok();
        }));

        var test = Kinds.Find("ollama")!.TestAsync(Values(server.BaseUrl.ToString()), Token);
        _host.Time.Advance(TimeSpan.FromSeconds(15));
        var result = await test;

        Assert.False(result.Succeeded);
        Assert.Equal("The server didn't answer within 15 seconds.", result.Message);
    }

    [Fact]
    public async Task Test_CancelledByTheCaller_Throws()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Kinds.Find("ollama")!.TestAsync(Values("http://127.0.0.1:1"), new CancellationToken(canceled: true)));
    }

    [Fact]
    public void OpenAICompatible_Fields_HaveAWriteOnlyApiKey()
    {
        var fields = Kinds.Find("openai-compatible")!.Fields;

        Assert.Equal(["baseUrl", "apiKey", "organization"], fields.Select(field => field.Id));
        Assert.Equal([false, true, false], fields.Select(field => field.Secret));
    }

    [Theory]
    [InlineData("http://localhost:1234/v1", true)]
    [InlineData("http://lmstudio.localhost/v1", false)]
    [InlineData("http://192.168.1.20:8000/v1", true)]
    [InlineData("http://[::1]:8000/v1", true)]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("http://8.8.8.8/v1", false)]
    [InlineData("not a url", false)]
    public void OpenAICompatible_BaseUrl_DecidesLocalOrExternal(string baseUrl, bool local)
    {
        Assert.Equal(local, Kinds.Find("openai-compatible")!.IsLocal(Values(baseUrl)));
    }

    [Theory]
    [InlineData(200, true, "Connected")]
    [InlineData(401, false, "refused the API key")]
    [InlineData(403, false, "refused the API key")]
    [InlineData(404, false, "answered 404")]
    public async Task OpenAICompatible_Test_ReadsTheModelList(int status, bool succeeded, string expected)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(status, """{"object":"list","data":[]}""")));

        var result = await Kinds.Find("openai-compatible")!.TestAsync(Values($"{server.BaseUrl}v1", apiKey: "sk-test"), Token);

        Assert.Equal(succeeded, result.Succeeded);
        Assert.Contains(expected, result.Message, StringComparison.Ordinal);
        Assert.Equal("Bearer sk-test", Assert.Single(server.Requests).Authorization);
    }

    [Fact]
    public async Task OpenAICompatible_TestWithoutAKey_SendsNoAuthorization()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(200, """{"object":"list","data":[]}""")));

        await Kinds.Find("openai-compatible")!.TestAsync(Values($"{server.BaseUrl}v1/"), Token);

        Assert.Null(Assert.Single(server.Requests).Authorization);
    }

    [Fact]
    public async Task OpenAICompatible_Chat_UsesTheModelOfEachRequest()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/chat/completions", () => FakeModelServer.Json(200, OpenAIReply)));
        using var client = Kinds.Find("openai-compatible")!.CreateChatClient(Values($"{server.BaseUrl}v1", apiKey: "sk-test", organization: "org-1"));

        var first = await client.GetResponseAsync("Hello", new ChatOptions { ModelId = "gpt-test" }, Token);
        await client.GetResponseAsync("Hello", new ChatOptions { ModelId = "gpt-other" }, Token);

        Assert.Equal("Hello from OpenAI", first.Text);
        var requests = server.Requests.ToList();
        Assert.Contains("\"model\":\"gpt-test\"", requests[0].Body, StringComparison.Ordinal);
        Assert.Contains("\"model\":\"gpt-other\"", requests[1].Body, StringComparison.Ordinal);
        Assert.All(requests, request => Assert.Equal(("Bearer sk-test", "org-1"), (request.Authorization, request.Organization)));
    }

    [Fact]
    public async Task OpenAICompatible_Streaming_UsesTheModelOfTheRequest()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapPost("/v1/chat/completions", () =>
            Results.Text($"data: {OpenAIChunk}\n\ndata: [DONE]\n\n", "text/event-stream")));
        using var client = Kinds.Find("openai-compatible")!.CreateChatClient(Values($"{server.BaseUrl}v1"));

        var text = string.Empty;
        await foreach (var update in client.GetStreamingResponseAsync("Hello", new ChatOptions { ModelId = "gpt-test" }, Token))
        {
            text += update.Text;
        }

        Assert.Equal("Hi", text);
    }

    [Fact]
    public async Task OpenAICompatible_ChatWithoutAModel_AsksForOne()
    {
        using var client = Kinds.Find("openai-compatible")!.CreateChatClient(Values("http://localhost:1234/v1"));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => client.GetResponseAsync("Hello", cancellationToken: Token));

        Assert.Equal("No model was chosen for this credential.", exception.Message);
    }

    [Fact]
    public void OpenAICompatible_ChatClient_OffersOnlyItself()
    {
        using var client = Kinds.Find("openai-compatible")!.CreateChatClient(Values("http://localhost:1234/v1"));

        Assert.Same(client, client.GetService(typeof(IChatClient)));
        Assert.Null(client.GetService(typeof(string)));
        Assert.Null(client.GetService(typeof(IChatClient), "key"));
    }

    [Fact]
    public void Registry_DuplicateIds_AreRefused()
    {
        var echo = Kinds.Find("echo")!;

        Assert.Throws<ArgumentException>(() => new CredentialKindRegistry([echo, echo]));
        Assert.Throws<ArgumentNullException>(() => new CredentialKindRegistry(null!));
        Assert.Null(Kinds.Find("missing"));
        Assert.Null(Kinds.Find(null));
    }

    private static CredentialValues Values(string baseUrl, string? apiKey = null, string? organization = null)
    {
        var settings = new Dictionary<string, string> { ["baseUrl"] = baseUrl };
        if (organization is not null)
        {
            settings["organization"] = organization;
        }

        return new CredentialValues(settings, apiKey is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["apiKey"] = apiKey });
    }

    private static int ClosedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
