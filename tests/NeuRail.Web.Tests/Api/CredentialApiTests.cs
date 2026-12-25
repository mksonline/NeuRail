using System.Net;
using System.Net.Http.Json;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>The credential endpoints (R1.16): kinds, create, update, delete and test; secrets never leave the server.</summary>
public sealed class CredentialApiTests : IAsyncLifetime
{
    private const string ApiKey = "sk-test-do-not-leak-0123456789";
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    /// <summary>An Echo credential to send.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The request body.</returns>
    public static CredentialInputDto Echo(string name) => new(name, "echo", new Dictionary<string, string?>(), new Dictionary<string, string?>());

    internal static CredentialInputDto OpenAi(string name, string? apiKey) => new(
        name,
        "openai-compatible",
        new Dictionary<string, string?> { ["baseUrl"] = "https://api.example.test/v1" },
        new Dictionary<string, string?> { ["apiKey"] = apiKey });

    [Fact]
    public async Task Kinds_ListEchoOllamaAndOpenAiWithTheirFields()
    {
        var kinds = (await _client.GetFromJsonAsync<CredentialKindDto[]>("api/v1/credential-kinds", TestContext.Current.CancellationToken))!;

        Assert.Equal(["claude", "database", "echo", "ollama", "openai-compatible"], kinds.Select(kind => kind.Id).Order(StringComparer.Ordinal));
        Assert.True(Assert.Single(Assert.Single(kinds, kind => kind.Id == "database").Fields, field => field.Id == "connectionString").Secret);
        var openAi = Assert.Single(kinds, kind => kind.Id == "openai-compatible");
        Assert.True(Assert.Single(openAi.Fields, field => field.Id == "apiKey").Secret);
        var claude = Assert.Single(kinds, kind => kind.Id == "claude");
        Assert.True(Assert.Single(claude.Fields, field => field.Id == "apiKey") is { Secret: true, Required: true });
    }

    [Fact]
    public async Task Create_WithSecret_ReturnsHasSecretButNeverTheSecret()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("api/v1/credentials", OpenAi("OpenAI", ApiKey), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(ct);
        var credential = (await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!;
        Assert.True(credential.HasSecret);
        Assert.False(credential.IsLocal);
        Assert.Equal("https://api.example.test/v1", credential.Settings["baseUrl"]);
        Assert.DoesNotContain(ApiKey, body, StringComparison.Ordinal);
        Assert.DoesNotContain(ApiKey, await _client.GetStringAsync("api/v1/credentials", ct), StringComparison.Ordinal);
        Assert.DoesNotContain(_factory.Logs, message => message.Contains(ApiKey, StringComparison.Ordinal));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var row = await db.Credentials.IgnoreQueryFilters().SingleAsync(row => row.Id == credential.Id, ct);
        Assert.DoesNotContain(ApiKey, row.ProtectedSecrets ?? string.Empty, StringComparison.Ordinal);
        Assert.True(await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == AuditEventTypes.CredentialCreated, ct));
    }

    [Fact]
    public async Task Update_WithoutSecret_KeepsTheStoredSecret()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", OpenAi("OpenAI", ApiKey), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var input = OpenAi("OpenAI renamed", null) with { Secrets = new Dictionary<string, string?>() };

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", input, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!;
        Assert.Equal("OpenAI renamed", updated.Name);
        Assert.True(updated.HasSecret);
    }

    [Fact]
    public async Task Update_EmptySecret_ClearsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", OpenAi("OpenAI", ApiKey), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", OpenAi("OpenAI", null), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!.HasSecret);
    }

    [Fact]
    public async Task Create_MissingNameAndRequiredField_Is400WithAProblemPerField()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/credentials",
            new CredentialInputDto("", "openai-compatible", new Dictionary<string, string?>(), new Dictionary<string, string?>()),
            TestContext.Current.CancellationToken);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "name");
        Assert.True(errors.TryGetProperty("baseUrl", out _), errors.ToString());
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://169.254.169.254/latest")]
    [InlineData("http://127.0.0.1:11434")]
    public async Task Create_BlockedOrBadBaseUrl_Is400(string baseUrl)
    {
        // This test server allows no private networks, so loopback is refused like a metadata address (R1.12).
        var input = new CredentialInputDto("Ollama", "ollama", new Dictionary<string, string?> { ["baseUrl"] = baseUrl }, new Dictionary<string, string?>());

        var response = await _client.PostAsJsonAsync("api/v1/credentials", input, TestContext.Current.CancellationToken);

        await ProjectApiTests.AssertProblemAsync(response, "baseUrl");
    }

    [Fact]
    public async Task Create_UnknownKind_Is400()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/credentials", new CredentialInputDto("X", "nope", new Dictionary<string, string?>(), new Dictionary<string, string?>()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_Invalid_Is400()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", Echo("Echo"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", Echo(""), ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Delete_Existing_RemovesIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", Echo("Echo"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/credentials/{created.Id}", ct)).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<CredentialDto[]>("api/v1/credentials", ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/credentials/{created.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Test_Echo_Passes()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", Echo("Echo"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var result = (await (await _client.PostAsync($"api/v1/credentials/{created.Id}/test", null, ct)).Content.ReadFromJsonAsync<CredentialTestDto>(ct))!;

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Test_OllamaNotRunning_FailsWithARecommendation()
    {
        // As on a developer machine: private networks allowed, and nothing listening on the Ollama port.
        await using var factory = new NeuRailAppFactory { AllowPrivateNetworks = true };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var ollama = new CredentialInputDto(
            "Local Ollama", "ollama", new Dictionary<string, string?> { ["baseUrl"] = $"http://127.0.0.1:{ClosedPort()}" }, new Dictionary<string, string?>());
        var response = await client.PostAsJsonAsync("api/v1/credentials", ollama, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var result = (await (await client.PostAsync($"api/v1/credentials/{created.Id}/test", null, ct)).Content.ReadFromJsonAsync<CredentialTestDto>(ct))!;

        Assert.True(created.IsLocal);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.False(string.IsNullOrWhiteSpace(result.Recommendation));
    }

    [Fact]
    public async Task Test_Missing_Is404()
    {
        var response = await _client.PostAsync($"api/v1/credentials/{Guid.Empty}/test", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // A loopback port nobody listens on once the listener is disposed.
    private static int ClosedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
