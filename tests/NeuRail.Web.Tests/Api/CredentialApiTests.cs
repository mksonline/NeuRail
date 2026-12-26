using System.Net;
using System.Net.Http.Json;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The credential endpoints (R1.16): kinds, create, update, delete and test; secrets never leave the server. Since the
/// vault (R10.1, DEC-171) they keep database connections only: an assistant's provider is refused here, and its key is a
/// credential of the vault (<see cref="ApiKeyApiTests"/>, <see cref="AssistantApiTests"/>).
/// </summary>
public sealed class CredentialApiTests : IAsyncLifetime
{
    private const string Password = "pw-do-not-leak-0123456789";
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    /// <summary>A SQL Server connection to send; its connection string is the secret.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="connectionString">The secret, or <see langword="null"/> to send none.</param>
    /// <returns>The request body.</returns>
    internal static CredentialInputDto SqlServer(string name, string? connectionString = $"Server=db.example;Database=Sales;User ID=reader;Password={Password}") => new(
        name,
        "database",
        new Dictionary<string, string?> { ["engine"] = "sqlserver" },
        connectionString is null ? new Dictionary<string, string?>() : new Dictionary<string, string?> { ["connectionString"] = connectionString });

    [Fact]
    public async Task Kinds_ListEachWithItsFieldsAndWhetherItIsAnAssistantsProvider()
    {
        var kinds = (await _client.GetFromJsonAsync<CredentialKindDto[]>("api/v1/credential-kinds", TestContext.Current.CancellationToken))!;

        Assert.Equal(["claude", "database", "echo", "ollama", "openai-compatible"], kinds.Select(kind => kind.Id).Order(StringComparer.Ordinal));
        var database = Assert.Single(kinds, kind => kind.Id == "database");
        Assert.True(Assert.Single(database.Fields, field => field.Id == "connectionString").Secret);
        Assert.Equal(["database"], kinds.Where(kind => !kind.IsAssistant).Select(kind => kind.Id));
        var openAi = Assert.Single(kinds, kind => kind.Id == "openai-compatible");
        Assert.True(Assert.Single(openAi.Fields, field => field.Id == "apiKey").Secret);
        var claude = Assert.Single(kinds, kind => kind.Id == "claude");
        Assert.True(Assert.Single(claude.Fields, field => field.Id == "apiKey") is { Secret: true, Required: true });
    }

    [Fact]
    public async Task Create_WithSecret_ReturnsHasSecretButNeverTheSecret()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("api/v1/credentials", SqlServer("Sales"), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(ct);
        var credential = (await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!;
        Assert.True(credential.HasSecret);
        Assert.False(credential.IsLocal);
        Assert.Equal("sqlserver", credential.Settings["engine"]);
        Assert.DoesNotContain(Password, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, await _client.GetStringAsync("api/v1/credentials", ct), StringComparison.Ordinal);
        Assert.DoesNotContain(_factory.Logs, message => message.Contains(Password, StringComparison.Ordinal));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var row = await db.Credentials.IgnoreQueryFilters().SingleAsync(row => row.Id == credential.Id, ct);
        Assert.DoesNotContain(Password, row.ProtectedSecrets ?? string.Empty, StringComparison.Ordinal);
        Assert.True(await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == AuditEventTypes.CredentialCreated, ct));
    }

    [Fact]
    public async Task Update_WithoutSecret_KeepsTheStoredSecret()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", SqlServer("Sales"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", SqlServer("Sales renamed", null), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<CredentialDto>(ct))!;
        Assert.Equal("Sales renamed", updated.Name);
        Assert.True(updated.HasSecret);
    }

    // The only secret these rows still have is one their engine requires, so emptying it is refused; an optional key
    // was an assistant's, which is now a credential of the vault.
    [Fact]
    public async Task Update_EmptyRequiredSecret_Is400AndKeepsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", SqlServer("Sales"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", SqlServer("Sales", string.Empty), ct);

        await ProjectApiTests.AssertProblemAsync(response, "connectionString");
        Assert.True(Assert.Single((await _client.GetFromJsonAsync<CredentialDto[]>("api/v1/credentials", ct))!).HasSecret);
    }

    [Fact]
    public async Task Create_MissingNameAndRequiredField_Is400WithAProblemPerField()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/credentials",
            new CredentialInputDto("", "database", new Dictionary<string, string?> { ["engine"] = " " }, new Dictionary<string, string?>()),
            TestContext.Current.CancellationToken);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "name");
        Assert.True(errors.TryGetProperty("engine", out _), errors.ToString());
    }

    [Theory]
    [InlineData("echo")]
    [InlineData("ollama")]
    [InlineData("openai-compatible")]
    [InlineData("claude")]
    public async Task Create_AnAssistantsProvider_Is400AndStoresNothing(string kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var input = new CredentialInputDto(
            "Model", kind, new Dictionary<string, string?> { ["baseUrl"] = "https://api.example.test/v1" }, new Dictionary<string, string?> { ["apiKey"] = Password });

        var response = await _client.PostAsJsonAsync("api/v1/credentials", input, ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "kind");
        Assert.Contains("Assistants", errors.ToString(), StringComparison.Ordinal);
        Assert.Empty((await _client.GetFromJsonAsync<CredentialDto[]>("api/v1/credentials", ct))!);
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
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", SqlServer("Sales"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        var response = await _client.PutAsJsonAsync($"api/v1/credentials/{created.Id}", SqlServer(""), ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Delete_Existing_RemovesIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var created = (await (await _client.PostAsJsonAsync("api/v1/credentials", SqlServer("Sales"), ct)).Content.ReadFromJsonAsync<CredentialDto>(ct))!;

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/credentials/{created.Id}", ct)).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<CredentialDto[]>("api/v1/credentials", ct))!);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/credentials/{created.Id}", ct)).StatusCode);
    }

    [Fact]
    public async Task Test_Missing_Is404()
    {
        var response = await _client.PostAsync($"api/v1/credentials/{Guid.Empty}/test", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
