using System.Net;
using System.Net.Http.Json;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The assistant endpoints (R1.36, R10.2, R10.3): the AI as a provider, an address, its models and the name of its
/// credential, kept per workspace, tested and audited. A credential's secret goes only to a host it is bound to.
/// </summary>
public sealed class AssistantApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    internal static AssistantInputDto Input(string name = "Reviewer") => new(
        name, " Reviews drafts ", "echo", null, null, [" llama3.2 ", "llama3.2", "qwen3:4b"], "critic", new Dictionary<string, string> { ["harshness"] = "4" }, "Be brief.", 0.3, 200);

    private const string Secret = "sk-test-do-not-leak-0123456789";

    [Fact]
    public async Task Create_Valid_Returns201AndIsAudited()
    {
        var response = await _client.PostAsJsonAsync("api/v1/assistants", Input(), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var assistant = (await response.Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        Assert.Equal(("Reviewer", "Reviews drafts", "echo", null, "llama3.2", "critic", "4"), (assistant.Name, assistant.Description, assistant.Provider, assistant.Credential, assistant.Model, assistant.Role, assistant.RoleDials["harshness"]));
        Assert.Equal(["llama3.2", "qwen3:4b"], assistant.Models);
        Assert.True(assistant.IsLocal);
        Assert.Equal($"/api/v1/assistants/{assistant.Id}", response.Headers.Location?.OriginalString);
        Assert.Contains(await AuditTypesAsync(), type => type == AuditEventTypes.AssistantCreated);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("provider")]
    [InlineData("credential")]
    [InlineData("models")]
    [InlineData("role")]
    [InlineData("roleDials")]
    [InlineData("temperature")]
    [InlineData("maxOutputTokens")]
    [InlineData("systemPrompt")]
    public async Task Create_Invalid_Is400AtTheField(string field)
    {
        var input = field switch
        {
            "name" => Input() with { Name = " " },
            "provider" => Input() with { Provider = "database" },
            "credential" => AssistantSeeds.At("Hosted", "openai-compatible", AssistantSeeds.OpenAiUrl, "Nobody"),
            "models" => Input() with { Models = [new string('m', 201)] },
            "role" => Input() with { Role = "wizard" },
            "roleDials" => Input() with { RoleDials = new Dictionary<string, string> { ["harshness"] = "9" } },
            "temperature" => Input() with { Temperature = 3 },
            "maxOutputTokens" => Input() with { MaxOutputTokens = 0 },
            _ => Input() with { SystemPrompt = new string('x', 4001) },
        };

        var response = await _client.PostAsJsonAsync("api/v1/assistants", input, Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task Create_NameInUseInAnyCase_Is400()
    {
        await _client.PostAsJsonAsync("api/v1/assistants", Input(), Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", Input("REVIEWER"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_NameThatDiffersOnlyInALetterOutsideAscii_Is400()
    {
        // The database tells É from é, the checks before a run don't: two such names would let one stand in for the other.
        await _client.PostAsJsonAsync("api/v1/assistants", Input("Émile"), Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", Input("émile"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_ModelNamesTooLongTogetherAsStored_Is400AtTheModels()
    {
        // Each name is within its limit; written out for the database, the list isn't.
        var models = Enumerable.Range(0, 100).Select(number => new string('é', 190) + number).ToList();

        var response = await _client.PostAsJsonAsync("api/v1/assistants", Input() with { Models = models }, Ct);

        await ProjectApiTests.AssertProblemAsync(response, "models");
    }

    [Fact]
    public async Task UpdateGetDelete_Assistant_Works()
    {
        var created = await CreateAsync();

        var updated = await _client.PutAsJsonAsync($"api/v1/assistants/{created.Id}", Input("Editor") with { Role = null, RoleDials = null }, Ct);
        var got = await _client.GetFromJsonAsync<AssistantDto>($"api/v1/assistants/{created.Id}", Ct);
        var deleted = await _client.DeleteAsync($"api/v1/assistants/{created.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(("Editor", null, 0), (got!.Name, got.Role, got.RoleDials.Count));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/assistants/{created.Id}", Ct)).StatusCode);
        Assert.Contains(AuditEventTypes.AssistantDeleted, await AuditTypesAsync());
    }

    [Fact]
    public async Task List_Search_FindsByName()
    {
        await CreateAsync("Reviewer");
        await CreateAsync("Teacher");

        var page = await _client.GetFromJsonAsync<AssistantPageDto>("api/v1/assistants?search=teach", Ct);

        Assert.Equal("Teacher", Assert.Single(page!.Items).Name);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task Usage_ProjectsThatNameIt_AreListed()
    {
        var assistant = await CreateAsync();
        var project = await NeuRailAppFactory.CreateProjectAsync(_client, "Uses it");
        await _factory.SetWorkflowDocumentAsync(project, "{\"widgets\":[{\"id\":\"llm\",\"type\":\"flowchemy.llm-chat\",\"properties\":{\"assistant\":\"reviewer\"}}]}");
        await NeuRailAppFactory.CreateProjectAsync(_client, "Doesn't");

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/assistants/{assistant.Id}/usage", Ct);

        Assert.Equal("Uses it", Assert.Single(usage!.Projects));
    }

    [Fact]
    public async Task Test_EchoModel_RepliesThroughTheRole()
    {
        var assistant = await CreateAsync();

        var result = await (await _client.PostAsync($"api/v1/assistants/{assistant.Id}/test", null, Ct)).Content.ReadFromJsonAsync<AssistantTestDto>(Ct);

        Assert.True(result!.Succeeded, result.Message);
        Assert.StartsWith("ECHO:", result.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/assistants/{Guid.NewGuid()}/test", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Assistants_OfAnotherWorkspace_Are404UnlistedAndUnchanged()
    {
        var assistant = await CreateAsync();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/assistants/{assistant.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/assistants/{assistant.Id}/usage", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/assistants/{assistant.Id}/test", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/assistants/{assistant.Id}", Input("Stolen"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/assistants/{assistant.Id}", Ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<AssistantPageDto>("api/v1/assistants", Ct))!.Total);
        Assert.Equal("Reviewer", (await _client.GetFromJsonAsync<AssistantDto>($"api/v1/assistants/{assistant.Id}", Ct))!.Name);
    }

    [Theory]
    [InlineData("POST", "api/v1/assistants")]
    [InlineData("PUT", "api/v1/assistants/{0}")]
    [InlineData("DELETE", "api/v1/assistants/{0}")]
    public async Task Write_WithoutAntiforgeryToken_Is400AndChangesNothing(string method, string path)
    {
        var assistant = await CreateAsync();
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(System.Globalization.CultureInfo.InvariantCulture, path, assistant.Id))
        {
            Content = JsonContent.Create(Input("Forged")),
        };

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Reviewer", Assert.Single((await _client.GetFromJsonAsync<AssistantPageDto>("api/v1/assistants", Ct))!.Items).Name);
    }

    [Fact]
    public async Task Create_WithACredentialBoundToItsHost_Is201AndNeverCarriesTheSecret()
    {
        var response = await AssistantSeeds.OpenAiAsync(_client, "Hosted", Secret, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var assistant = (await response.Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        Assert.Equal(("openai-compatible", AssistantSeeds.KeyOf("Hosted"), false), (assistant.Provider, assistant.Credential, assistant.IsLocal));
        Assert.Equal(AssistantSeeds.OpenAiUrl, assistant.Settings["baseUrl"]);
        Assert.DoesNotContain(Secret, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, await _client.GetStringAsync("api/v1/assistants", Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(_factory.Logs, message => message.Contains(Secret, StringComparison.Ordinal));
        await using var scope = _factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Assistants.IgnoreQueryFilters().SingleAsync(row => row.Id == assistant.Id, Ct);
        Assert.DoesNotContain(Secret, row.Settings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_SecretAmongTheSettings_Is400AndStoresNothing()
    {
        var input = AssistantSeeds.At("Hosted", "openai-compatible", AssistantSeeds.OpenAiUrl, null) with
        {
            Settings = new Dictionary<string, string> { ["baseUrl"] = AssistantSeeds.OpenAiUrl, ["apiKey"] = Secret },
        };

        var response = await _client.PostAsJsonAsync("api/v1/assistants", input, Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "apiKey");
        Assert.DoesNotContain(Secret, errors.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, (await _client.GetFromJsonAsync<AssistantPageDto>("api/v1/assistants", Ct))!.Total);
    }

    [Fact]
    public async Task Create_CredentialBoundToAnotherHost_Is400AtTheCredential()
    {
        await AssistantSeeds.KeyAsync(_client, "OpenAiKey", Secret, "api.openai.com", Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Hosted", "openai-compatible", "https://evil.example.test/v1", "OpenAiKey"), Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "credential");
        Assert.Contains("evil.example.test", errors.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, (await _client.GetFromJsonAsync<AssistantPageDto>("api/v1/assistants", Ct))!.Total);
    }

    [Fact]
    public async Task Create_CredentialForAProviderThatTakesNone_Is400AtTheCredential()
    {
        await AssistantSeeds.KeyAsync(_client, "OpenAiKey", Secret, "api.openai.com", Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.Echo("Offline") with { Credential = "OpenAiKey" }, Ct);

        await ProjectApiTests.AssertProblemAsync(response, "credential");
    }

    [Fact]
    public async Task Create_CredentialOfAnotherWorkspace_Is400AsIfItDidntExist()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        await AssistantSeeds.KeyAsync(other, "BobsKey", Secret, "api.example.test", Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Hosted", "openai-compatible", AssistantSeeds.OpenAiUrl, "BobsKey"), Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "credential");
        Assert.Contains("doesn't have", errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_PlainHttpToAPublicHostWithACredential_Is400AtTheAddress()
    {
        await AssistantSeeds.KeyAsync(_client, "Key", Secret, "api.example.test", Ct);

        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Hosted", "openai-compatible", "http://api.example.test/v1", "Key"), Ct);

        var errors = await ProjectApiTests.AssertProblemAsync(response, "baseUrl");
        Assert.Contains("https", errors.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://169.254.169.254/latest")]
    [InlineData("http://127.0.0.1:11434")]
    public async Task Create_BlockedOrBadAddress_Is400(string baseUrl)
    {
        // This test server allows no private networks, so loopback is refused like a metadata address (R1.12).
        var response = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Ollama", "ollama", baseUrl, null), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "baseUrl");
    }

    // Demo step 1 (R10.3): an assistant pointed at another host is refused until its key is entered again for that host.
    [Fact]
    public async Task Update_AddressOnAnotherHost_IsRefusedUntilTheKeyIsEnteredAgainForIt()
    {
        var assistant = (await (await AssistantSeeds.OpenAiAsync(_client, "Hosted", Secret, Ct)).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        var moved = AssistantSeeds.At("Hosted", "openai-compatible", "https://other.example.test/v1", assistant.Credential);
        var key = Assert.Single((await _client.GetFromJsonAsync<ApiKeyPageDto>("api/v1/api-keys", Ct))!.Items);

        var refused = await _client.PutAsJsonAsync($"api/v1/assistants/{assistant.Id}", moved, Ct);
        var hostAlone = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(null, null, "api.example.test other.example.test"), Ct);
        var stillRefused = await _client.PutAsJsonAsync($"api/v1/assistants/{assistant.Id}", moved, Ct);
        var hostWithValue = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(null, Secret, "api.example.test other.example.test"), Ct);
        var accepted = await _client.PutAsJsonAsync($"api/v1/assistants/{assistant.Id}", moved, Ct);

        await ProjectApiTests.AssertProblemAsync(refused, "credential");
        await ProjectApiTests.AssertProblemAsync(hostAlone, "value");
        await ProjectApiTests.AssertProblemAsync(stillRefused, "credential");
        Assert.Equal(HttpStatusCode.OK, hostWithValue.StatusCode);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    // The address and the key are two rows that two people may edit, so the binding is checked at every use too.
    [Fact]
    public async Task Test_KeyReboundElsewhereAfterTheSave_IsRefusedWithoutACall()
    {
        var assistant = (await (await AssistantSeeds.OpenAiAsync(_client, "Hosted", Secret, Ct, shape: input => input with { Models = ["gpt-test"] })).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        var key = Assert.Single((await _client.GetFromJsonAsync<ApiKeyPageDto>("api/v1/api-keys", Ct))!.Items);
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(null, Secret, "elsewhere.example.test"), Ct)).StatusCode);

        var result = (await (await _client.PostAsync($"api/v1/assistants/{assistant.Id}/test", null, Ct)).Content.ReadFromJsonAsync<AssistantTestDto>(Ct))!;

        Assert.False(result.Succeeded);
        Assert.Contains("elsewhere.example.test", result.Message, StringComparison.Ordinal);
        Assert.Contains("api.example.test", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_OllamaNotRunning_FailsWithARecommendation()
    {
        // As on a developer machine: private networks allowed, and nothing listening on the Ollama port.
        await using var factory = new NeuRailAppFactory { AllowPrivateNetworks = true };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var created = await client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Ollama", "ollama", $"http://127.0.0.1:{ClosedPort()}", null, "llama3.2"), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assistant = (await created.Content.ReadFromJsonAsync<AssistantDto>(Ct))!;

        var result = (await (await client.PostAsync($"api/v1/assistants/{assistant.Id}/test", null, Ct)).Content.ReadFromJsonAsync<AssistantTestDto>(Ct))!;

        Assert.True(assistant.IsLocal);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.False(string.IsNullOrWhiteSpace(result.Recommendation));
    }

    [Fact]
    public async Task Test_NoModelListed_SaysSoUnlessTheProviderNeedsNone()
    {
        await using var factory = new NeuRailAppFactory { AllowPrivateNetworks = true };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var ollama = (await (await client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At("Ollama", "ollama", "http://127.0.0.1:11434", null), Ct)).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        var echo = (await (await AssistantSeeds.EchoAsync(client, "Echo", Ct)).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;

        var without = (await (await client.PostAsync($"api/v1/assistants/{ollama.Id}/test", null, Ct)).Content.ReadFromJsonAsync<AssistantTestDto>(Ct))!;
        var offline = (await (await client.PostAsync($"api/v1/assistants/{echo.Id}/test", null, Ct)).Content.ReadFromJsonAsync<AssistantTestDto>(Ct))!;

        Assert.False(without.Succeeded);
        Assert.Contains("no model", without.Message, StringComparison.Ordinal);
        Assert.True(offline.Succeeded, offline.Message);
    }

    [Fact]
    public async Task Models_AProviderThatListsNone_SaysToTypeThem()
    {
        var response = await _client.PostAsJsonAsync("api/v1/assistants/models", new AssistantModelsInputDto("Echo", "echo", null, null), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listed = (await response.Content.ReadFromJsonAsync<AssistantModelsDto>(Ct))!;
        Assert.True(listed.Succeeded);
        Assert.Empty(listed.Models);
        Assert.Contains("Type", listed.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Models_CredentialBoundToAnotherHost_IsRefusedWithoutACall()
    {
        await AssistantSeeds.KeyAsync(_client, "OpenAiKey", Secret, "api.openai.com", Ct);

        var response = await _client.PostAsJsonAsync(
            "api/v1/assistants/models",
            new AssistantModelsInputDto("Hosted", "openai-compatible", new Dictionary<string, string> { ["baseUrl"] = "https://evil.example.test/v1" }, "OpenAiKey"),
            Ct);

        var listed = (await response.Content.ReadFromJsonAsync<AssistantModelsDto>(Ct))!;
        Assert.False(listed.Succeeded);
        Assert.Contains("evil.example.test", listed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Models_CredentialOfAnotherWorkspace_IsRefusedAsIfItDidntExist()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        await AssistantSeeds.KeyAsync(other, "BobsKey", Secret, "api.example.test", Ct);

        var response = await _client.PostAsJsonAsync(
            "api/v1/assistants/models",
            new AssistantModelsInputDto("Hosted", "openai-compatible", new Dictionary<string, string> { ["baseUrl"] = AssistantSeeds.OpenAiUrl }, "BobsKey"),
            Ct);

        var listed = (await response.Content.ReadFromJsonAsync<AssistantModelsDto>(Ct))!;
        Assert.False(listed.Succeeded);
        Assert.Contains("doesn't have", listed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Models_UnknownProvider_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/assistants/models", new AssistantModelsInputDto("X", "database", null, null), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "provider");
    }

    // A loopback port nobody listens on once the listener is disposed.
    private static int ClosedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task<AssistantDto> CreateAsync(string name = "Reviewer") =>
        (await (await _client.PostAsJsonAsync("api/v1/assistants", Input(name), Ct)).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;

    private async Task<List<string>> AuditTypesAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Select(audit => audit.Type).ToListAsync(Ct);
    }
}
