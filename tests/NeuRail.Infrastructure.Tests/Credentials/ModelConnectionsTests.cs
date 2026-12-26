using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>
/// The one place that turns an assistant's name into a provider and its values (DEC-171): what a check before a run
/// learns without a secret, what a save checks, and asking a provider for its models (R10.2) through the binding (R10.3).
/// </summary>
public sealed class ModelConnectionsTests : IAsyncLifetime
{
    private const string Secret = "sk-secret-123";

    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task ListAsync_Assistants_SaysWhichAreLocalWithoutOpeningAny()
    {
        await _host.AddAssistantAsync("Echo", "echo");
        await _host.AddAssistantAsync("Local", "ollama", """{"baseUrl":"http://localhost:11434"}""");
        await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", Secret, hosts: "elsewhere.example");
        await _host.AddAssistantAsync("Retired", "retired-kind");
        await _host.AddAssistantAsync("Sales", "database");

        var facts = await WithAsync(connections => connections.ListAsync(Token));

        Assert.Equal(
            [("Echo", "echo", true), ("Hosted", "openai-compatible", false), ("Local", "ollama", true), ("Retired", null, false), ("Sales", null, false)],
            facts.Values.OrderBy(each => each.Name, StringComparer.Ordinal).Select(each => (each.Name, each.Provider?.Id, each.IsLocal)));
        Assert.True(facts.ContainsKey("hosted"));
    }

    [Fact]
    public async Task IsLocalAsync_ByName_KnowsLocalExternalAndMissing()
    {
        await _host.AddAssistantAsync("Local", "ollama", """{"baseUrl":"http://localhost:11434"}""");
        await _host.AddAssistantAsync("Hosted", "ollama", """{"baseUrl":"https://ollama.example.com"}""");

        Assert.True(await WithAsync(connections => connections.IsLocalAsync("Local", Token)));
        Assert.False(await WithAsync(connections => connections.IsLocalAsync("Hosted", Token)));
        Assert.Null(await WithAsync(connections => connections.IsLocalAsync("Nope", Token)));
    }

    public static TheoryData<string, string, string?, string, string> Unusable => new()
    {
        { "retired-kind", "{}", null, "provider", "which this server doesn't offer" },
        { "ollama", "{}", null, "baseUrl", "it has no Base URL" },
        { "ollama", """{"baseUrl":"ftp://nas"}""", null, "baseUrl", "Enter an http or https URL" },
        { "claude", """{"baseUrl":"https://api.anthropic.com"}""", null, "credential", "it has no credential, and Claude (Anthropic) needs its API key" },
        { "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", "Missing", "credential", "which this workspace doesn't have" },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task CheckAsync_AssistantThatCantBeUsed_NamesTheField(string provider, string settings, string? credential, string field, string says)
    {
        var row = new Assistant { Name = "New", Provider = provider, Settings = settings, CredentialName = credential, Model = string.Empty };

        var problem = await WithAsync(connections => connections.CheckAsync(row, Token));

        Assert.Equal(field, problem!.Field);
        Assert.Contains(says, problem.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(problem.Advice));
    }

    [Fact]
    public async Task CheckAsync_UsableAssistant_HasNoProblem()
    {
        var saved = await _host.AddAssistantAsync("Hosted", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""", Secret);

        Assert.Null(await WithAsync(connections => connections.CheckAsync(saved, Token)));
    }

    [Fact]
    public async Task OpenAsync_RowThatCantBeUsed_ThrowsItsProblem()
    {
        var row = new Assistant { Name = "New", Provider = "ollama", Model = string.Empty };

        var exception = await Assert.ThrowsAsync<WidgetException>(() => WithAsync(connections => connections.OpenAsync(row, Token)));

        Assert.Equal("The assistant \"New\" can't be used: it has no Base URL.", exception.Message);
        Assert.Equal("Edit the assistant under Assistants and save it again.", exception.Recommendation);
    }

    [Fact]
    public async Task ListModelsAsync_Ollama_GivesTheInstalledModelsByName()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet(
            "/api/tags", () => FakeModelServer.Json(200, """{"models":[{"name":"qwen3:4b"},{"name":"llama3.2"}]}""")));
        var row = await _host.AddAssistantAsync("Local", "ollama", $$"""{"baseUrl":"{{server.BaseUrl}}"}""");

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Null(problem);
        Assert.Equal(["llama3.2", "qwen3:4b"], models);
    }

    [Fact]
    public async Task ListModelsAsync_OpenAiCompatible_SendsTheKeyToItsHostAndKeepsOnlyNames()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(
            200, """{"object":"list","data":[{"id":"gpt-b"},{"id":"gpt-a"},{"id":"gpt-a"},{"id":7},{"id":""},"x",{"name":"no id"}]}""")));
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""", Secret);

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Null(problem);
        Assert.Equal(["gpt-a", "gpt-b"], models);
        Assert.Equal($"Bearer {Secret}", Assert.Single(server.Requests).Authorization);
    }

    [Theory]
    [InlineData(404, "not here")]
    [InlineData(200, "<html>A router</html>")]
    [InlineData(200, "[1,2]")]
    [InlineData(200, """{"data":"none"}""")]
    public async Task ListModelsAsync_ServerThatDoesntListThem_GivesNone(int status, string body)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => Results.Content(body, "application/json", statusCode: status)));
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""");

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Null(problem);
        Assert.Empty(models);
    }

    [Fact]
    public async Task ListModelsAsync_AnswerLongerThanTheLimit_GivesNone()
    {
        var body = $$"""{"data":[{"id":"{{new string('m', OpenAICompatibleCredentialKind.MaxModelListLength)}}"}]}""";
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(200, body)));
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""");

        var (models, _) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
    }

    [Theory]
    [InlineData("ollama", "/api/tags", "")]
    [InlineData("claude", "/v1/models", "")]
    [InlineData("openai-compatible", "/v1/models", "v1")]
    public async Task ListModelsAsync_AnswerOverTheByteLimit_IsNeverTakenIn(string provider, string path, string basePath)
    {
        // Whatever the provider's library would read, no more than the limit comes into memory.
        var body = $$"""{"models":[],"data":[],"has_more":false,"padding":"{{new string('x', HttpCredentialKind.MaxListBytes + 1000)}}"}""";
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet(path, () => FakeModelServer.Json(200, body)));
        var row = await _host.AddAssistantAsync("Far", provider, $$"""{"baseUrl":"{{server.BaseUrl}}{{basePath}}"}""", provider == "ollama" ? null : Secret);

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
        Assert.NotNull(problem);
        Assert.DoesNotContain(Secret, problem.Message + problem.Advice, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ollama", "/api/tags")]
    [InlineData("claude", "/v1/models")]
    public async Task ListModelsAsync_AnswerThatIsNoList_IsAProblemAndNotAnError(string provider, string path)
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet(path, () => Results.Content("<html>A router</html>", "text/html", statusCode: 200)));
        var row = await _host.AddAssistantAsync("Far", provider, $$"""{"baseUrl":"{{server.BaseUrl}}"}""", provider == "ollama" ? null : Secret);

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
        Assert.NotNull(problem);
    }

    [Fact]
    public async Task ListAsync_TwoNamesThatDifferOnlyInALetterTheDatabaseTellsApart_NeitherCountsAsLocal()
    {
        // The database tells É from é; the checks before a run don't. Neither may pass on the strength of the other.
        await _host.AddAssistantAsync("Émile", "ollama", """{"baseUrl":"http://localhost:11434"}""");
        await _host.AddAssistantAsync("émile", "openai-compatible", """{"baseUrl":"https://api.example.com/v1"}""");

        var facts = await WithAsync(connections => connections.ListAsync(Token));

        var twin = Assert.Single(facts).Value;
        Assert.False(twin.IsLocal);
        Assert.Null(twin.Provider);
    }

    [Fact]
    public async Task ListModelsAsync_Claude_GivesItsModels()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(
            200,
            """{"data":[{"type":"model","id":"claude-opus-5-6","display_name":"Claude Opus 5.6","created_at":"2026-01-01T00:00:00Z"}],"has_more":false,"first_id":"claude-opus-5-6","last_id":"claude-opus-5-6"}""")));
        var row = await _host.AddAssistantAsync("Claude", "claude", $$"""{"baseUrl":"{{server.BaseUrl}}"}""", Secret);

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Null(problem);
        Assert.Equal(["claude-opus-5-6"], models);
        Assert.Equal($"Bearer {Secret}", Assert.Single(server.Requests).Authorization);
    }

    [Fact]
    public async Task ListModelsAsync_CredentialBoundToAnotherHost_IsRefusedAndNothingIsSent()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet("/v1/models", () => FakeModelServer.Json(200, """{"data":[]}""")));
        var row = await _host.AddAssistantAsync("Hosted", "openai-compatible", $$"""{"baseUrl":"{{server.BaseUrl}}v1"}""", Secret, hosts: "api.openai.com");

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
        Assert.Equal(ModelConnections.CredentialField, problem!.Field);
        Assert.Equal(ModelConnections.BindingAdvice, problem.Advice);
        Assert.DoesNotContain(Secret, problem.Message + problem.Advice, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task ListModelsAsync_ServerThatRefusesTheKey_SaysSoWithoutIt()
    {
        await using var server = await FakeModelServer.StartAsync(app => app.MapGet(
            "/v1/models", () => FakeModelServer.Json(401, ClaudeWire.Error("authentication_error", $"{Secret} is wrong"))));
        var row = await _host.AddAssistantAsync("Claude", "claude", $$"""{"baseUrl":"{{server.BaseUrl}}"}""", Secret);

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
        Assert.Equal((ModelConnections.ModelsField, "The model server refused the key of \"Claude\"."), (problem!.Field, problem.Message));
        Assert.DoesNotContain(Secret, problem.Message + problem.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListModelsAsync_ServerThatIsntThere_SaysSo()
    {
        var row = await _host.AddAssistantAsync("Local", "ollama", """{"baseUrl":"http://127.0.0.1:1"}""");

        var (models, problem) = await WithAsync(connections => connections.ListModelsAsync(row, Token));

        Assert.Empty(models);
        Assert.Equal("Couldn't reach the model server of \"Local\".", problem!.Message);
    }

    [Fact]
    public void BindingProblem_HostInTheList_IsAllowedInAnyCaseAndByWildcard()
    {
        var kind = _host.Services.GetRequiredService<CredentialKindRegistry>().Find("openai-compatible")!;
        var settings = new Dictionary<string, string> { ["baseUrl"] = "https://API.Example.com/v1" };

        Assert.Null(ModelConnections.BindingProblem("A", kind, settings, Key("api.example.com")));
        Assert.Null(ModelConnections.BindingProblem("A", kind, settings, Key("other.test\n*.example.com")));
        Assert.NotNull(ModelConnections.BindingProblem("A", kind, settings, Key("example.com")));
        Assert.NotNull(ModelConnections.BindingProblem("A", kind, settings, Key(null)));
        Assert.Contains("its address", ModelConnections.BindingProblem("A", kind, new Dictionary<string, string>(), Key("api.example.com")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public void ReadSettingsAndModels_Unreadable_AreEmpty(string json)
    {
        var row = new Assistant { Name = "A", Settings = json, Models = json == "[1]" ? """{"a":1}""" : json, Model = "kept" };

        Assert.Empty(ModelConnections.ReadSettings(row));
        Assert.Empty(ModelConnections.ReadModels(row));
    }

    [Fact]
    public void ReadModels_RowOfAnEarlierVersion_IsItsOneModel()
    {
        Assert.Equal(["llama3.2"], ModelConnections.ReadModels(new Assistant { Name = "A", Model = "llama3.2" }));
        Assert.Empty(ModelConnections.ReadModels(new Assistant { Name = "A", Model = string.Empty }));
    }

    private static ApiKey Key(string? hosts) => new() { Name = "K", ProtectedValue = "x", Hosts = hosts };

    private async Task<T> WithAsync<T>(Func<ModelConnections, Task<T>> action)
    {
        await using var scope = _host.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ModelConnections>());
    }
}
