using System.Net;
using System.Net.Http.Json;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>The assistant endpoints (R1.36): a named model setup with a role, kept per workspace, tested and audited.</summary>
public sealed class AssistantApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    internal static AssistantInputDto Input(string name = "Reviewer") => new(
        name, " Reviews drafts ", "Local Ollama", "llama3.2", "critic", new Dictionary<string, string> { ["harshness"] = "4" }, "Be brief.", 0.3, 200);

    [Fact]
    public async Task Create_Valid_Returns201AndIsAudited()
    {
        var response = await _client.PostAsJsonAsync("api/v1/assistants", Input(), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var assistant = (await response.Content.ReadFromJsonAsync<AssistantDto>(Ct))!;
        Assert.Equal(("Reviewer", "Reviews drafts", "Local Ollama", "llama3.2", "critic", "4"), (assistant.Name, assistant.Description, assistant.Credential, assistant.Model, assistant.Role, assistant.RoleDials["harshness"]));
        Assert.Equal($"/api/v1/assistants/{assistant.Id}", response.Headers.Location?.OriginalString);
        Assert.Contains(await AuditTypesAsync(), type => type == AuditEventTypes.AssistantCreated);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("credential")]
    [InlineData("model")]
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
            "credential" => Input() with { Credential = "Nobody" },
            "model" => Input() with { Model = "" },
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

    private async Task<AssistantDto> CreateAsync(string name = "Reviewer") =>
        (await (await _client.PostAsJsonAsync("api/v1/assistants", Input(name), Ct)).Content.ReadFromJsonAsync<AssistantDto>(Ct))!;

    private async Task<List<string>> AuditTypesAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Select(audit => audit.Type).ToListAsync(Ct);
    }
}
