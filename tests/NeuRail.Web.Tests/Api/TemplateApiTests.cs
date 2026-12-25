using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>The Marketplace and Save as template (R1.42, demo step 18): starters, the workspace's own templates, and Use.</summary>
public sealed class TemplateApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task List_NewWorkspace_HasTheStarters()
    {
        var templates = await ListAsync();

        Assert.Equal(["hello-world", "summarise-document"], templates.Select(template => template.Id));
        Assert.All(templates, template => Assert.True(template.BuiltIn));
        Assert.All(templates, template => Assert.NotEmpty(template.Widgets));
    }

    [Fact]
    public async Task List_SearchAndCategory_Filter()
    {
        var search = await ListAsync("?search=summar");
        var category = await ListAsync("?category=Nothing");

        Assert.Equal("summarise-document", Assert.Single(search).Id);
        Assert.Empty(category);
    }

    [Fact]
    public async Task Use_Starter_CreatesAProjectThatRuns()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Echo"), Ct);

        var result = await UseAsync("hello-world");

        var project = Assert.IsType<ProjectDto>(result.Project);
        var run = await _client.PostAsJsonAsync(
            $"api/v1/projects/{project.Id}/workflows/main/runs",
            new RunRequestDto((await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{project.Id}/workflows/main", Ct))!.Document),
            Ct);
        Assert.Contains("\"status\":\"succeeded\"", await run.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Use_DocumentStarter_CreatesTheProjectAndSaysWhatToFillIn()
    {
        var result = await UseAsync("summarise-document");

        Assert.NotNull(result.Project);
        Assert.Contains(result.Issues, issue => issue.Severity == NeuRail.Core.Validation.IssueSeverity.Error);
    }

    [Fact]
    public async Task Use_UnknownTemplate_Is404()
    {
        var unknown = await _client.PostAsync("api/v1/templates/no-such-starter/use", null, Ct);
        var missing = await _client.PostAsync($"api/v1/templates/{Guid.NewGuid()}/use", null, Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (unknown.StatusCode, missing.StatusCode));
    }

    [Fact]
    public async Task Save_ProjectWithAFile_DropsTheFileAndCanBeUsed()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var upload = await _client.PostAsync($"api/v1/projects/{id}/files", FileApiTests.Upload("notes.md", "# Notes"u8.ToArray()), Ct);
        var file = (await upload.Content.ReadFromJsonAsync<StoredFileDto>(Ct))!;
        await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, ProjectTransferApiTests.Loader(file.Id.ToString())), Ct);

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto(" Summariser ", "Mine", "Docs"), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var template = (await response.Content.ReadFromJsonAsync<TemplateDto>(Ct))!;
        Assert.Equal(("Summariser", "Mine", "Docs", false), (template.Title, template.Description, template.Category, template.BuiltIn));
        Assert.Equal(template.Id, (await ListAsync())[2].Id);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Templates.IgnoreQueryFilters().SingleAsync(Ct);
            Assert.DoesNotContain(file.Id.ToString(), stored.Document, StringComparison.Ordinal);
            Assert.Null(ProjectSerializer.Read(stored.Document).Project!.Workflows[0].Widgets[0].Properties!["file"]);
        }

        var used = await UseAsync(template.Id);
        Assert.True(used.Project is not null, string.Join(" | ", used.Issues.Select(issue => $"{issue.Code} {issue.Path} {issue.Message}")));
        Assert.Equal("Summariser", used.Project.Name);
        Assert.Contains(used.Issues, issue => issue.Path == "workflows[0].widgets[0].properties.store"); // "Choose a store, or an uploaded file."
    }

    [Fact]
    public async Task Save_KeyTypedIntoAProperty_IsRefusedNamingThePropertyNotTheValue()
    {
        const string key = "sk-abcdefghijklmnop1234";
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var saved = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, ProjectTransferApiTests.Loader(key)), Ct);
        Assert.True(saved.IsSuccessStatusCode);

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Summariser", null, null), Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        Assert.Contains("the property \"file\" holds what looks like a secret", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, (await ListAsync()).Count);
    }

    [Fact]
    public async Task Save_EmptyTitle_Is400()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("  ", null, null), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("title", out _));
    }

    [Fact]
    public async Task Save_DescriptionAndCategoryTooLong_Are400AtTheirFields()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Mine", new string('d', 501), new string('c', 51)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("description", out _) && errors.TryGetProperty("category", out _), errors.ToString());
    }

    [Fact]
    public async Task Delete_OwnTemplateOrStarter_RemovesOnlyTheOwn()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var template = (await (await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Mine", null, null), Ct))
            .Content.ReadFromJsonAsync<TemplateDto>(Ct))!;

        var starter = await _client.DeleteAsync("api/v1/templates/hello-world", Ct);
        var own = await _client.DeleteAsync($"api/v1/templates/{template.Id}", Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NoContent), (starter.StatusCode, own.StatusCode));
        Assert.Equal(2, (await ListAsync()).Count);
    }

    [Fact]
    public async Task SaveAndDelete_OwnTemplate_AreAuditedByTitle()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var template = (await (await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Mine", null, null), Ct))
            .Content.ReadFromJsonAsync<TemplateDto>(Ct))!;

        await _client.DeleteAsync($"api/v1/templates/{template.Id}", Ct);

        Assert.Equal($"Mine ({template.Id})", Assert.Single(await AuditsAsync(AuditEventTypes.TemplateSaved)).Subject);
        Assert.Equal($"Mine ({template.Id})", Assert.Single(await AuditsAsync(AuditEventTypes.TemplateDeleted)).Subject);
    }

    [Fact]
    public async Task Templates_OfAnotherWorkspace_AreNotFound()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var template = (await (await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Mine", null, null), Ct))
            .Content.ReadFromJsonAsync<TemplateDto>(Ct))!;
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(2, (await other.GetFromJsonAsync<TemplateDto[]>("api/v1/templates", Ct))!.Length);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/templates/{template.Id}/use", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/templates/{template.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Stolen", null, null), Ct)).StatusCode);
        Assert.Equal(3, (await ListAsync()).Count);
    }

    [Fact]
    public async Task Save_WithoutAntiforgeryToken_Is400()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/template", new TemplateInputDto("Mine", null, null), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<IReadOnlyList<TemplateDto>> ListAsync(string query = "") =>
        (await _client.GetFromJsonAsync<TemplateDto[]>($"api/v1/templates{query}", Ct))!;

    private async Task<ImportResultDto> UseAsync(string id)
    {
        var response = await _client.PostAsync($"api/v1/templates/{id}/use", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<List<AuditEvent>> AuditsAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(entry => entry.Type == type).ToListAsync(Ct);
    }
}
