using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The rules every endpoint shares: 401 without a session, 404 for another workspace's ids, antiforgery on writes,
/// security headers on every response and rate limits on sensitive requests (docs/SECURITY.md).
/// </summary>
public sealed class ApiSecurityTests : IAsyncLifetime
{
    private static readonly Guid Missing = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private readonly NeuRailAppFactory _factory = new();

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/v1/projects" },
        { "POST", "/api/v1/projects" },
        { "GET", $"/api/v1/projects/{Missing}" },
        { "PUT", $"/api/v1/projects/{Missing}" },
        { "DELETE", $"/api/v1/projects/{Missing}" },
        { "GET", $"/api/v1/projects/{Missing}/files" },
        { "POST", $"/api/v1/projects/{Missing}/files" },
        { "DELETE", $"/api/v1/projects/{Missing}/files/{Missing}" },
        { "POST", $"/api/v1/projects/{Missing}/workflows" },
        { "GET", $"/api/v1/projects/{Missing}/workflows/main" },
        { "PUT", $"/api/v1/projects/{Missing}/workflows/main" },
        { "GET", $"/api/v1/projects/{Missing}/workflows/main/versions" },
        { "GET", $"/api/v1/projects/{Missing}/workflows/main/versions/1" },
        { "POST", $"/api/v1/projects/{Missing}/workflows/main/versions/1/restore" },
        { "POST", $"/api/v1/projects/{Missing}/workflows/main/runs" },
        { "GET", $"/api/v1/projects/{Missing}/workflows/main/pins" },
        { "PUT", $"/api/v1/projects/{Missing}/workflows/main/pins/a/text" },
        { "DELETE", $"/api/v1/projects/{Missing}/workflows/main/pins/a/text" },
        { "POST", $"/api/v1/projects/{Missing}/workflows/main/check" },
        { "GET", "/api/v1/store-files?store=Data&path=photo.jpg" },
        { "GET", "/api/v1/runs" },
        { "GET", $"/api/v1/runs/{Missing}" },
        { "DELETE", $"/api/v1/runs/{Missing}" },
        { "DELETE", "/api/v1/runs?before=2026-01-01" },
        { "POST", "/api/v1/runs/abc/pause" },
        { "POST", "/api/v1/runs/abc/step" },
        { "POST", "/api/v1/runs/abc/step-into" },
        { "POST", "/api/v1/runs/abc/continue" },
        { "POST", "/api/v1/runs/abc/continue-with-edits" },
        { "POST", "/api/v1/runs/abc/stop" },
        { "GET", "/api/v1/runs/abc/events" },
        { "GET", $"/api/v1/projects/{Missing}/workflows/main/runs/active" },
        { "POST", "/api/v1/runs/abc/approvals/x" },
        { "GET", "/api/v1/templates" },
        { "POST", $"/api/v1/projects/{Missing}/template" },
        { "POST", "/api/v1/templates/hello-world/use" },
        { "DELETE", $"/api/v1/templates/{Missing}" },
        { "GET", $"/api/v1/projects/{Missing}/export" },
        { "POST", "/api/v1/projects/import" },
        { "POST", $"/api/v1/projects/{Missing}/duplicate" },
        { "GET", "/api/v1/widgets" },
        { "GET", "/api/v1/credential-kinds" },
        { "GET", "/api/v1/credentials" },
        { "POST", "/api/v1/credentials" },
        { "POST", "/api/v1/assistants/models" },
        { "PUT", $"/api/v1/credentials/{Missing}" },
        { "DELETE", $"/api/v1/credentials/{Missing}" },
        { "POST", $"/api/v1/credentials/{Missing}/test" },
        { "GET", "/api/v1/variables" },
        { "POST", "/api/v1/variables" },
        { "GET", $"/api/v1/variables/{Missing}" },
        { "PUT", $"/api/v1/variables/{Missing}" },
        { "DELETE", $"/api/v1/variables/{Missing}" },
        { "GET", $"/api/v1/variables/{Missing}/usage" },
        { "GET", "/api/v1/api-keys" },
        { "POST", "/api/v1/api-keys" },
        { "GET", $"/api/v1/api-keys/{Missing}" },
        { "PUT", $"/api/v1/api-keys/{Missing}" },
        { "DELETE", $"/api/v1/api-keys/{Missing}" },
        { "GET", $"/api/v1/api-keys/{Missing}/usage" },
        { "GET", "/api/v1/document-stores/setup" },
        { "GET", "/api/v1/document-stores" },
        { "POST", "/api/v1/document-stores" },
        { "GET", $"/api/v1/document-stores/{Missing}" },
        { "PUT", $"/api/v1/document-stores/{Missing}" },
        { "DELETE", $"/api/v1/document-stores/{Missing}" },
        { "GET", $"/api/v1/document-stores/{Missing}/usage" },
        { "GET", $"/api/v1/document-stores/{Missing}/browse" },
        { "POST", $"/api/v1/document-stores/{Missing}/test" },
        { "GET", $"/api/v1/document-stores/{Missing}/connect" },
        { "POST", $"/api/v1/document-stores/{Missing}/files" },
        { "DELETE", $"/api/v1/document-stores/{Missing}/files?path=a.md" },
        { "GET", "/api/v1/tools" },
        { "GET", "/api/v1/tools/status" },
        { "POST", "/api/v1/tools" },
        { "GET", $"/api/v1/tools/{Missing}" },
        { "PUT", $"/api/v1/tools/{Missing}" },
        { "DELETE", $"/api/v1/tools/{Missing}" },
        { "GET", $"/api/v1/tools/{Missing}/usage" },
        { "POST", $"/api/v1/tools/{Missing}/test" },
        { "POST", $"/api/v1/projects/{Missing}/tool-confirmations/pending" },
        { "POST", $"/api/v1/projects/{Missing}/tool-confirmations" },
        { "GET", "/api/v1/environment" },
        { "GET", "/api/v1/projects/categories" },
        { "PUT", $"/api/v1/projects/{Missing}/configuration" },
        { "GET", "/api/v1/assistants" },
        { "POST", "/api/v1/assistants" },
        { "GET", $"/api/v1/assistants/{Missing}" },
        { "PUT", $"/api/v1/assistants/{Missing}" },
        { "DELETE", $"/api/v1/assistants/{Missing}" },
        { "GET", $"/api/v1/assistants/{Missing}/usage" },
        { "POST", $"/api/v1/assistants/{Missing}/test" },
        { "GET", "/api/v1/limits" },
        { "GET", "/api/v1/storage" },
        { "POST", $"/api/v1/projects/{Missing}/artifacts/clear" },
        { "GET", $"/api/v1/projects/{Missing}/artifacts" },
        { "GET", $"/api/v1/projects/{Missing}/artifacts/{Missing}" },
        { "GET", $"/api/v1/projects/{Missing}/artifacts/{Missing}/content" },
        { "GET", $"/api/v1/projects/{Missing}/artifacts/{Missing}/download" },
        { "POST", $"/api/v1/projects/{Missing}/artifacts/{Missing}/pin" },
        { "DELETE", $"/api/v1/projects/{Missing}/artifacts/{Missing}" },
        { "GET", $"/api/v1/projects/{Missing}/decisions" },
        { "GET", "/api/v1/preferences" },
        { "PUT", "/api/v1/preferences" },
        { "GET", "/api/v1/conversations" },
        { "GET", $"/api/v1/conversations/{Missing}" },
        { "DELETE", $"/api/v1/conversations/{Missing}" },
        { "DELETE", "/api/v1/conversations" },
        { "GET", "/api/v1/ontologies" },
        { "POST", "/api/v1/ontologies" },
        { "POST", "/api/v1/ontologies/import" },
        { "POST", "/api/v1/ontologies/check" },
        { "GET", $"/api/v1/ontologies/{Missing}" },
        { "PUT", $"/api/v1/ontologies/{Missing}" },
        { "PUT", $"/api/v1/ontologies/{Missing}/layout" },
        { "DELETE", $"/api/v1/ontologies/{Missing}" },
        { "GET", $"/api/v1/ontologies/{Missing}/usage" },
        { "GET", $"/api/v1/ontologies/{Missing}/export" },
        { "POST", $"/api/v1/ontologies/{Missing}/refresh-suggestions" },
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Endpoint_WithoutSession_Is401(string method, string path)
    {
        await _factory.AddUserAsync("ada@neurail.test", "correct horse battery");
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };

        var response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Projects_OfAnotherWorkspace_Are404AndUnlisted()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var id = await NeuRailAppFactory.CreateProjectAsync(owner, "Ada's project");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/projects/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/projects/{id}", new { name = "Stolen" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/projects/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/projects/{id}/files", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/projects/{id}/files", FileApiTests.Upload("notes.md", "hi"u8.ToArray()), ct)).StatusCode);
        var otherList = await other.GetFromJsonAsync<JsonElement>("api/v1/projects", ct);
        Assert.Equal((0, 0), (otherList.GetProperty("items").GetArrayLength(), otherList.GetProperty("total").GetInt32()));
        Assert.Equal("Ada's project", (await owner.GetFromJsonAsync<JsonElement>($"api/v1/projects/{id}", ct)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Files_OfAnotherWorkspace_Are404()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(owner, "Ada's project");
        var otherProject = await NeuRailAppFactory.CreateProjectAsync(other, "Bob's project");
        var ct = TestContext.Current.CancellationToken;
        var upload = await owner.PostAsync($"api/v1/projects/{projectId}/files", FileApiTests.Upload("notes.md", "hi"u8.ToArray()), ct);
        var fileId = (await upload.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/projects/{projectId}/files/{fileId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/projects/{otherProject}/files/{fileId}", ct)).StatusCode);
        Assert.Single((await owner.GetFromJsonAsync<JsonElement[]>($"api/v1/projects/{projectId}/files", ct))!);
    }

    [Fact]
    public async Task Credentials_OfAnotherWorkspace_Are404AndUnlisted()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.SqlServer("Ada's database"), ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/credentials/{id}", CredentialApiTests.SqlServer("Stolen"), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/credentials/{id}/test", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/credentials/{id}", ct)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<JsonElement[]>("api/v1/credentials", ct))!);
        Assert.Single((await owner.GetFromJsonAsync<JsonElement[]>("api/v1/credentials", ct))!);
    }

    [Fact]
    public async Task Variables_OfAnotherWorkspace_Are404AndUnlisted()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/variables", new { name = "Audience", kind = "static", value = "World" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/variables/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/variables/{id}/usage", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/variables/{id}", new { name = "Stolen", kind = "static", value = "x" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/variables/{id}", ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<JsonElement>("api/v1/variables", ct)).GetProperty("total").GetInt32());
        var mine = await owner.GetFromJsonAsync<JsonElement>($"api/v1/variables/{id}", ct);
        Assert.Equal(("Audience", "World"), (mine.GetProperty("name").GetString(), mine.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task VariableUsage_SkipsAnotherWorkspacesProjects()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/variables", new { name = "Audience", kind = "static", value = "World" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        var bobsProject = await NeuRailAppFactory.CreateProjectAsync(other, "Bob's project");
        await _factory.SetWorkflowDocumentAsync(bobsProject, "{\"nodes\":[{\"properties\":{\"text\":\"$var:Audience\"}}]}");

        var usage = await owner.GetFromJsonAsync<JsonElement>($"api/v1/variables/{id}/usage", ct);

        Assert.Equal(0, usage.GetProperty("projects").GetArrayLength());
    }

    [Theory]
    [InlineData("POST", "api/v1/variables")]
    [InlineData("PUT", "api/v1/variables/{0}")]
    [InlineData("DELETE", "api/v1/variables/{0}")]
    public async Task VariableWrite_WithoutAntiforgeryToken_Is400AndChangesNothing(string method, string path)
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await client.PostAsJsonAsync("api/v1/variables", new { name = "Audience", kind = "static", value = "World" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(System.Globalization.CultureInfo.InvariantCulture, path, id))
        {
            Content = JsonContent.Create(new { name = "Forged", kind = "static", value = "x" }),
        };

        var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("api/v1/variables", ct);
        var only = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal("Audience", only.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Ontologies_OfAnotherWorkspace_Are404UnlistedAndUnchanged()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/ontologies", new { name = "Sales", format = "yaml", document = "name: Sales\n" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        var forged = new { name = "Stolen", format = "yaml", document = "name: Stolen\n", version = 1 };

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/ontologies/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/ontologies/{id}/usage", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/ontologies/{id}/export", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/ontologies/{id}", forged, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"api/v1/ontologies/{id}/refresh-suggestions", new { sources = new[] { new { name = "Db" } } }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/ontologies/{id}", ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<JsonElement>("api/v1/ontologies", ct)).GetProperty("total").GetInt32());

        // The same name is free in another workspace, and an import there can't reach the first.
        Assert.Equal(HttpStatusCode.Created, (await other.PostAsJsonAsync("api/v1/ontologies", new { name = "Sales", format = "yaml", document = "name: Sales\n" }, ct)).StatusCode);
        var mine = await owner.GetFromJsonAsync<JsonElement>($"api/v1/ontologies/{id}", ct);
        Assert.Equal(("Sales", 1), (mine.GetProperty("name").GetString(), mine.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task OntologyCheck_ImportsAnotherWorkspacesOntology_CantFollowIt()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        await owner.PostAsJsonAsync("api/v1/ontologies", new { name = "Shared", format = "yaml", document = "name: Shared\nclasses:\n  Secretive: {}\n" }, ct);

        var response = await other.PostAsJsonAsync("api/v1/ontologies/check", new { format = "yaml", document = "name: Mine\nimports: [Shared]\n" }, ct);

        var issues = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("issues");
        Assert.Contains(issues.EnumerateArray(), issue => issue.GetProperty("issue").GetProperty("code").GetString() == "FCH7104");
    }

    [Theory]
    [InlineData("POST", "api/v1/ontologies")]
    [InlineData("POST", "api/v1/ontologies/import")]
    [InlineData("PUT", "api/v1/ontologies/{0}")]
    [InlineData("DELETE", "api/v1/ontologies/{0}")]
    [InlineData("POST", "api/v1/ontologies/{0}/refresh-suggestions")]
    public async Task OntologyWrite_WithoutAntiforgeryToken_Is400AndChangesNothing(string method, string path)
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await client.PostAsJsonAsync("api/v1/ontologies", new { name = "Sales", format = "yaml", document = "name: Sales\n" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(System.Globalization.CultureInfo.InvariantCulture, path, id))
        {
            Content = JsonContent.Create(new { name = "Forged", format = "yaml", document = "name: Forged\n", version = 1, fileName = "f.yaml", content = "name: Forged\n" }),
        };

        var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("api/v1/ontologies", ct);
        var only = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("Sales", 1), (only.GetProperty("name").GetString(), (await client.GetFromJsonAsync<JsonElement>($"api/v1/ontologies/{id}", ct)).GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task ApiKeys_OfAnotherWorkspace_Are404UnlistedAndUnchanged()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/api-keys", new { name = "OpenAIKey", description = "Ada's", value = "sk-ada", hosts = "api.openai.com" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/api-keys/{id}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/api-keys/{id}/usage", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/api-keys/{id}", new { description = "Stolen", value = "sk-bob", hosts = "api.openai.com" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/api-keys/{id}", ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<JsonElement>("api/v1/api-keys", ct)).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Created, (await other.PostAsJsonAsync("api/v1/api-keys", new { name = "OpenAIKey", value = "sk-bob", hosts = "api.openai.com" }, ct)).StatusCode);
        var mine = await owner.GetFromJsonAsync<JsonElement>($"api/v1/api-keys/{id}", ct);
        Assert.Equal("Ada's", mine.GetProperty("description").GetString());
        await using var scope = _factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<Infrastructure.Data.NeuRailDbContext>().ApiKeys.IgnoreQueryFilters().SingleAsync(row => row.Id == id, ct);
        Assert.Equal("sk-ada", scope.ServiceProvider.GetRequiredService<Infrastructure.Vaults.ApiKeyVault>().Unprotect(row.ProtectedValue));
    }

    [Fact]
    public async Task ApiKeyUsage_SkipsAnotherWorkspacesProjects()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/api-keys", new { name = "OpenAIKey", value = "sk-ada", hosts = "api.openai.com" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        var bobsProject = await NeuRailAppFactory.CreateProjectAsync(other, "Bob's project");
        await _factory.SetWorkflowDocumentAsync(bobsProject, "{\"nodes\":[{\"properties\":{\"key\":\"$api:OpenAIKey\"}}]}");

        var usage = await owner.GetFromJsonAsync<JsonElement>($"api/v1/api-keys/{id}/usage", ct);

        Assert.Equal(0, usage.GetProperty("projects").GetArrayLength());
    }

    [Theory]
    [InlineData("POST", "api/v1/api-keys")]
    [InlineData("PUT", "api/v1/api-keys/{0}")]
    [InlineData("DELETE", "api/v1/api-keys/{0}")]
    public async Task ApiKeyWrite_WithoutAntiforgeryToken_Is400AndChangesNothing(string method, string path)
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await client.PostAsJsonAsync("api/v1/api-keys", new { name = "OpenAIKey", description = "Original", value = "sk-ada", hosts = "api.openai.com" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(System.Globalization.CultureInfo.InvariantCulture, path, id))
        {
            Content = JsonContent.Create(new { name = "Forged", description = "Forged", value = "sk-forged", hosts = "api.openai.com" }),
        };

        var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("api/v1/api-keys", ct);
        var only = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("OpenAIKey", "Original"), (only.GetProperty("name").GetString(), only.GetProperty("description").GetString()));
        await using var scope = _factory.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<Infrastructure.Data.NeuRailDbContext>().ApiKeys.IgnoreQueryFilters().SingleAsync(ct);
        Assert.Equal("sk-ada", scope.ServiceProvider.GetRequiredService<Infrastructure.Vaults.ApiKeyVault>().Unprotect(row.ProtectedValue));
    }

    [Fact]
    public async Task DocumentStores_OfAnotherWorkspace_Are404UnlistedAndUnchanged()
    {
        var owner = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await owner.PostAsJsonAsync("api/v1/document-stores", new { name = "Docs", description = "Ada's", kind = "local", root = "Documents" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        foreach (var path in new[] { "", "/usage", "/browse", "/connect" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/document-stores/{id}{path}", ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/document-stores/{id}/test", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/document-stores/{id}", new { name = "Stolen", kind = "local", root = "Documents" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/document-stores/{id}", ct)).StatusCode);
        Assert.Equal(0, (await other.GetFromJsonAsync<JsonElement>("api/v1/document-stores", ct)).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.Created, (await other.PostAsJsonAsync("api/v1/document-stores", new { name = "Docs", kind = "local", root = "Documents" }, ct)).StatusCode);
        var mine = await owner.GetFromJsonAsync<JsonElement>($"api/v1/document-stores/{id}", ct);
        Assert.Equal(("Docs", "Ada's"), (mine.GetProperty("name").GetString(), mine.GetProperty("description").GetString()));
    }

    [Theory]
    [InlineData("POST", "api/v1/document-stores")]
    [InlineData("PUT", "api/v1/document-stores/{0}")]
    [InlineData("DELETE", "api/v1/document-stores/{0}")]
    [InlineData("POST", "api/v1/document-stores/{0}/test")]
    public async Task DocumentStoreWrite_WithoutAntiforgeryToken_Is400AndChangesNothing(string method, string path)
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await client.PostAsJsonAsync("api/v1/document-stores", new { name = "Docs", description = "Original", kind = "local", root = "Documents" }, ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        using var request = new HttpRequestMessage(new HttpMethod(method), string.Format(System.Globalization.CultureInfo.InvariantCulture, path, id))
        {
            Content = JsonContent.Create(new { name = "Forged", description = "Forged", kind = "local", root = "Documents" }),
        };

        var response = await client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("api/v1/document-stores", ct);
        var only = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(("Docs", "Original"), (only.GetProperty("name").GetString(), only.GetProperty("description").GetString()));
    }

    [Fact]
    public async Task Write_WithoutAntiforgeryToken_Is400ProblemAndChangesNothing()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await client.PostAsJsonAsync("api/v1/projects", new { name = "Forged" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("api/v1/projects", TestContext.Current.CancellationToken)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Write_WithAnotherUsersToken_Is400()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        client.DefaultRequestHeaders.Add(NeuRailAppFactory.AntiforgeryHeader, other.DefaultRequestHeaders.GetValues(NeuRailAppFactory.AntiforgeryHeader));

        var response = await client.PostAsJsonAsync("api/v1/projects", new { name = "Forged" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutAntiforgeryToken_Is400()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(client, "Docs");
        client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await client.PostAsync($"api/v1/projects/{projectId}/files", FileApiTests.Upload("notes.md", "hi"u8.ToArray()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("/account/login")]
    [InlineData("/api/v1/projects")]
    [InlineData("/healthz")]
    public async Task Response_Always_CarriesTheSecurityHeaders(string path)
    {
        await _factory.AddUserAsync("ada@neurail.test", "correct horse battery");

        var response = await _factory.CreateClient().GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("script-src 'self' 'wasm-unsafe-eval'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval'", csp.Replace("wasm-unsafe-eval'", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Single(response.Headers.GetValues("Permissions-Policy"));
    }

    [Fact]
    public async Task UnknownPage_SignedIn_Is404()
    {
        var client = await _factory.SignedInClientAsync("ada@neurail.test");

        var response = await client.GetAsync(new Uri("/no-such-page", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SignInPage_TooManyRequests_Is429()
    {
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 2 };
        await factory.AddUserAsync("ada@neurail.test", "correct horse battery");
        var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        await client.GetAsync(new Uri("/account/login", UriKind.Relative), ct);
        await client.GetAsync(new Uri("/account/login", UriKind.Relative), ct);
        var third = await client.GetAsync(new Uri("/account/login", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task CredentialTest_TooManyRequests_Is429()
    {
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var created = await AssistantSeeds.EchoAsync(client, "Echo", ct);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        // The sign-in above used one request of the sign-in policy; the credential-test policy is separate.
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            statuses.Add((await client.PostAsync($"api/v1/assistants/{id}/test", null, ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task OntologyCheck_TooManyRequests_Is429()
    {
        // The editor checks as someone types, so the check has the editing budget and not the runs' smaller one (M18.2). Signing in takes three
        // requests of the smaller one, so four answers can only come from the editing budget.
        await using var factory = new NeuRailAppFactory { SensitiveRequestsPerMinute = 3, EditingRequestsPerMinute = 4 };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var ct = TestContext.Current.CancellationToken;
        var check = new NeuRail.Web.Client.Api.OntologyCheckDto("name: Sales", NeuRail.Core.Ontology.OntologyFormat.Yaml);

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            statuses.Add((await client.PostAsJsonAsync("api/v1/ontologies/check", check, ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }
}
