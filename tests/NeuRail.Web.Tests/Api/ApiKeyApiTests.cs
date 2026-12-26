using System.Net;
using System.Net.Http.Json;
using NeuRail.Core.References;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Vaults;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The API key endpoints (R1.39, owner decision Q19): the value goes in once, encrypted, and never comes back out; the
/// name can't change, the value can be replaced; a list with search and pages; the projects that use a key.
/// </summary>
public sealed class ApiKeyApiTests : IAsyncLifetime
{
    private const string Host = "api.example.com";

    private const string Secret = "sk-live-7f3a9c1e5b2d8f4a6c0e";
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Create_Returns201WithoutTheValue()
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", " Production account ", Secret, Host), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(Secret, body, StringComparison.Ordinal);
        var key = (await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!;
        Assert.Equal(("OpenAIKey", "Production account"), (key.Name, key.Description));
        Assert.Equal($"/api/v1/api-keys/{key.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal((DateTimeKind.Utc, key.CreatedAt), (key.ValueSetAt.Kind, key.ValueSetAt));
    }

    [Fact]
    public async Task Create_StoresTheValueEncryptedUnderItsOwnPurpose()
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);

        await using var scope = _factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().ApiKeys.IgnoreQueryFilters().SingleAsync(row => row.Id == key.Id, Ct);
        Assert.DoesNotContain(Secret, row.ProtectedValue, StringComparison.Ordinal);
        Assert.Equal(Secret, scope.ServiceProvider.GetRequiredService<ApiKeyVault>().Unprotect(row.ProtectedValue));
        Assert.Null(row.Description);
    }

    [Fact]
    public async Task Create_MultiLineValue_KeepsItExactly()
    {
        const string pem = "-----BEGIN KEY-----\r\nAAAA\tBBBB\n-----END KEY-----\n";
        var key = await CreateAsync("Pem", null, pem);

        Assert.Equal(pem, await StoredValueAsync(key.Id));
    }

    [Theory]
    [InlineData("1st")]
    [InlineData("has space")]
    [InlineData("")]
    [InlineData("Näme")]
    public async Task Create_BadName_Is400(string name)
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto(name, null, Secret, Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_NameInUseInAnyCase_Is400()
    {
        await CreateAsync("OpenAIKey", null, Secret);

        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("openaikey", null, "other", Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_VariableOfTheSameName_IsAllowed()
    {
        await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Token", VariableKind.Static, "x"), Ct);

        var key = await CreateAsync("Token", null, Secret);

        Assert.Equal("Token", key.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0000b")]
    [InlineData("a\u001bb")]
    public async Task Create_BadValue_Is400WithoutRepeatingIt(string value)
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("Key", null, value, Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Fact]
    public async Task Create_ValueTooLong_Is400WithoutRepeatingIt()
    {
        var value = Secret + new string('x', ApiKey.MaxValueLength);

        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("Key", null, value, Host), Ct);

        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Fact]
    public async Task Create_ValueAtTheLimit_IsKept()
    {
        var key = await CreateAsync("Long", null, new string('x', ApiKey.MaxValueLength));

        Assert.Equal(ApiKey.MaxValueLength, (await StoredValueAsync(key.Id)).Length);
    }

    [Fact]
    public async Task Create_NullValue_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new { name = "Key" }, Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
    }

    [Theory]
    [InlineData("two\nlines")]
    [InlineData("tab\there")]
    public async Task Create_DescriptionWithControlCharacters_Is400(string description)
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("Key", description, Secret, Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "description");
    }

    [Fact]
    public async Task Create_DescriptionTooLong_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("Key", new string('d', ApiKey.MaxDescriptionLength + 1), Secret, Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "description");
    }

    [Fact]
    public async Task Update_WithoutValue_ChangesTheDescriptionAndKeepsTheValue()
    {
        var key = await CreateAsync("OpenAIKey", "Old", Secret);

        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto("New", null, Host), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!;
        Assert.Equal(("OpenAIKey", "New", key.ValueSetAt), (updated.Name, updated.Description, updated.ValueSetAt));
        Assert.Equal(Secret, await StoredValueAsync(key.Id));
    }

    [Fact]
    public async Task Update_NewValue_ReplacesItWithoutReturningIt()
    {
        var key = await CreateAsync("OpenAIKey", "Keep", "old-value");

        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto("Keep", Secret, Host), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(Secret, await StoredValueAsync(key.Id));
    }

    [Fact]
    public async Task Update_EmptyDescription_RemovesIt()
    {
        var key = await CreateAsync("OpenAIKey", "Old", Secret);

        var updated = await (await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(" ", null, Host), Ct)).Content.ReadFromJsonAsync<ApiKeyDto>(Ct);

        Assert.Null(updated!.Description);
    }

    [Fact]
    public async Task Update_NameInTheBody_IsIgnored()
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);

        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new { name = "Renamed", description = "x", hosts = Host }, Ct);

        Assert.Equal("OpenAIKey", (await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Update_BlankValue_Is400AndKeepsTheOldOne(string value)
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);

        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(null, value, Host), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "value");
        Assert.Equal(Secret, await StoredValueAsync(key.Id));
    }

    [Fact]
    public async Task Update_Missing_Is404()
    {
        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{Guid.NewGuid()}", new ApiKeyUpdateDto(null, null, Host), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_Existing_ReturnsItWithoutTheValue()
    {
        var key = await CreateAsync("OpenAIKey", "Production", Secret);

        var response = await _client.GetAsync($"api/v1/api-keys/{key.Id}", Ct);

        Assert.DoesNotContain(Secret, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(key, await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct));
    }

    [Fact]
    public async Task Get_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/api-keys/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_RemovesItAndWritesAnAuditEntryWithTheName()
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);

        var response = await _client.DeleteAsync($"api/v1/api-keys/{key.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, (await ListAsync()).Total);
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(entry => entry.Type == AuditEventTypes.ApiKeyDeleted).SingleAsync(Ct);
        Assert.Equal("OpenAIKey", audit.Subject);
    }

    [Fact]
    public async Task Delete_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"api/v1/api-keys/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Changes_AreAuditedByNameOnly()
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);
        await _client.PutAsJsonAsync($"api/v1/api-keys/{key.Id}", new ApiKeyUpdateDto(null, Secret + "2", Host), Ct);

        await using var scope = _factory.Services.CreateAsyncScope();
        var entries = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(entry => entry.Type.StartsWith("api-key.")).OrderBy(entry => entry.Id).ToListAsync(Ct);
        Assert.Equal(
            [(AuditEventTypes.ApiKeyCreated, "OpenAIKey"), (AuditEventTypes.ApiKeyUpdated, "OpenAIKey")],
            entries.Select(entry => (entry.Type, entry.Subject)));
    }

    // R1.39: the value reaches no response, log line or audit entry, whatever the client asks for.
    [Fact]
    public async Task Value_NeverLeavesTheServer()
    {
        var bodies = new List<string>();
        var created = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", "Production", Secret, Host), Ct);
        bodies.Add(await created.Content.ReadAsStringAsync(Ct));
        var id = (await created.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!.Id;
        var replaced = await _client.PutAsJsonAsync($"api/v1/api-keys/{id}", new ApiKeyUpdateDto("Production", Secret + "-2", Host), Ct);
        bodies.Add(await replaced.Content.ReadAsStringAsync(Ct));
        var refused = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("openaikey", null, Secret + "-3", Host), Ct);
        bodies.Add(await refused.Content.ReadAsStringAsync(Ct));
        foreach (var path in new[] { "api/v1/api-keys", $"api/v1/api-keys?search={Secret[..8]}", $"api/v1/api-keys/{id}", $"api/v1/api-keys/{id}/usage" })
        {
            bodies.Add(await _client.GetStringAsync(path, Ct));
        }

        Assert.All(bodies, body => Assert.DoesNotContain(Secret, body, StringComparison.Ordinal));
        Assert.DoesNotContain(_factory.Logs, line => line.Contains(Secret, StringComparison.Ordinal));
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().ToListAsync(Ct);
        Assert.DoesNotContain(audit, entry => (entry.Subject ?? string.Empty).Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_SortsByNameAndServesTheLastPageWhenPastTheEnd()
    {
        await CreateAsync("beta", null, Secret);
        await CreateAsync("Alpha", null, Secret);
        await CreateAsync("Gamma", null, Secret);

        var page = await ListAsync("?page=5&pageSize=2");

        Assert.Equal((3, 2, 2), (page.Total, page.Page, page.PageSize));
        Assert.Equal("Gamma", Assert.Single(page.Items).Name);
        Assert.Equal(["Alpha", "beta"], (await ListAsync("?pageSize=2")).Items.Select(key => key.Name));
    }

    [Theory]
    [InlineData("open", "OpenAIKey")]
    [InlineData("STRIPE", "Payments")]
    public async Task List_Search_MatchesNameOrDescription(string search, string expected)
    {
        await CreateAsync("OpenAIKey", "Models", Secret);
        await CreateAsync("Payments", "Stripe account", Secret);

        var page = await ListAsync($"?search={search}");

        Assert.Equal(expected, Assert.Single(page.Items).Name);
    }

    [Fact]
    public async Task List_SearchForTheValue_FindsNothing()
    {
        await CreateAsync("OpenAIKey", null, Secret);

        Assert.Equal(0, (await ListAsync($"?search={Secret}")).Total);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=101")]
    public async Task List_BadPaging_Is400(string query)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"api/v1/api-keys{query}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Usage_ProjectsReferringToTheKey_AreNamed()
    {
        var key = await CreateAsync("OpenAIKey", null, Secret);
        var uses = await NeuRailAppFactory.CreateProjectAsync(_client, "Uses it");
        var variableOnly = await NeuRailAppFactory.CreateProjectAsync(_client, "Variable only");
        await SetMainWorkflowAsync(uses, "{\"nodes\":[{\"properties\":{\"header\":\"Bearer $api:openaikey\"}}]}");
        await SetMainWorkflowAsync(variableOnly, "{\"nodes\":[{\"properties\":{\"text\":\"$var:OpenAIKey\"}}]}");

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/api-keys/{key.Id}/usage", Ct);

        Assert.Equal(["Uses it"], usage!.Projects);
        Assert.Empty(usage.Assistants!);
    }

    [Fact]
    public async Task Usage_AssistantsThatNameTheCredential_AreNamed()
    {
        var key = (await (await AssistantSeeds.KeyAsync(_client, "OpenAiKey", Secret, "api.example.test", Ct)).Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!;
        await AssistantSeeds.KeyAsync(_client, "Other", Secret, "api.example.test", Ct);
        foreach (var (name, credential) in new[] { ("Writer", "OpenAiKey"), ("Analyst", "OpenAiKey"), ("Elsewhere", "Other") })
        {
            var saved = await _client.PostAsJsonAsync("api/v1/assistants", AssistantSeeds.At(name, "openai-compatible", AssistantSeeds.OpenAiUrl, credential, "m1"), Ct);
            Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        }

        var usage = await _client.GetFromJsonAsync<UsageDto>($"api/v1/api-keys/{key.Id}/usage", Ct);

        Assert.Equal(["Analyst", "Writer"], usage!.Assistants);
    }

    [Fact]
    public async Task Usage_Missing_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/api-keys/{Guid.NewGuid()}/usage", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("{\"p\":\"$api:OpenAIKey\"}", true)]
    [InlineData("{\"p\":\"$var:OpenAIKey\"}", false)]
    public void RefersTo_TellsTheSignsApart(string document, bool expected)
    {
        Assert.Equal(expected, ReferenceUsage.RefersTo(document, ReferenceSyntax.ApiKey, "OpenAIKey"));
    }

    [Fact]
    public async Task Create_HostsAndLimits_AreNormalizedAndReturned()
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", null, Secret, "https://API.openai.com/v1, *.Example.com", 60, 1000), Ct);

        var key = (await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!;
        Assert.Equal(("api.openai.com\n*.example.com", 60, 1000, 0), (key.Hosts, key.RequestsPerMinute, key.RequestsPerMonth, key.UsesThisMonth));
    }

    [Fact]
    public async Task Update_NoLimits_ClearsThemAndKeepsTheHosts()
    {
        var created = await (await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", null, Secret, "api.openai.com", 60, 1000), Ct)).Content.ReadFromJsonAsync<ApiKeyDto>(Ct);

        var updated = await (await _client.PutAsJsonAsync($"api/v1/api-keys/{created!.Id}", new ApiKeyUpdateDto(null, null, "api.openai.com"), Ct)).Content.ReadFromJsonAsync<ApiKeyDto>(Ct);

        Assert.Equal(("api.openai.com", null, null), (updated!.Hosts, updated.RequestsPerMinute, updated.RequestsPerMonth));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Update_NoHosts_Is400AndKeepsThem(string? hosts)
    {
        var created = await (await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", null, Secret, "api.openai.com"), Ct)).Content.ReadFromJsonAsync<ApiKeyDto>(Ct);

        var response = await _client.PutAsJsonAsync($"api/v1/api-keys/{created!.Id}", new ApiKeyUpdateDto(null, null, hosts), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "hosts");
        Assert.Equal("api.openai.com", (await _client.GetFromJsonAsync<ApiKeyDto>($"api/v1/api-keys/{created.Id}", Ct))!.Hosts);
    }

    [Theory]
    [InlineData("api.*.com", null, null, "hosts")]
    [InlineData(null, null, null, "hosts")]
    [InlineData(" , ", null, null, "hosts")]
    [InlineData("api.openai.com", 0, null, "requestsPerMinute")]
    [InlineData("api.openai.com", null, -1, "requestsPerMonth")]
    public async Task Create_BadHostsOrLimits_Is400AtTheField(string? hosts, int? perMinute, int? perMonth, string field)
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto("OpenAIKey", null, Secret, hosts, perMinute, perMonth), Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    private async Task<ApiKeyDto> CreateAsync(string name, string? description, string value)
    {
        var response = await _client.PostAsJsonAsync("api/v1/api-keys", new ApiKeyCreateDto(name, description, value, Host), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiKeyDto>(Ct))!;
    }

    private async Task<ApiKeyPageDto> ListAsync(string query = "") =>
        (await _client.GetFromJsonAsync<ApiKeyPageDto>($"api/v1/api-keys{query}", Ct))!;

    private async Task<string> StoredValueAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().ApiKeys.IgnoreQueryFilters().SingleAsync(row => row.Id == id, Ct);
        return scope.ServiceProvider.GetRequiredService<ApiKeyVault>().Unprotect(row.ProtectedValue);
    }

    private Task SetMainWorkflowAsync(Guid projectId, string document) => _factory.SetWorkflowDocumentAsync(projectId, document);
}
