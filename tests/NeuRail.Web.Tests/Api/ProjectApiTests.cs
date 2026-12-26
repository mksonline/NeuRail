using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>The project endpoints (R1.13): list with search, create with a main workflow, rename, delete.</summary>
public sealed class ProjectApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Create_Valid_Returns201WithTheProjectAndAMainWorkflow()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto("  Hello World  ", "  First try "), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var project = (await response.Content.ReadFromJsonAsync<ProjectDto>(ct))!;
        Assert.Equal("Hello World", project.Name);
        Assert.Equal("First try", project.Description);
        Assert.Equal($"/api/v1/projects/{project.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(DateTimeKind.Utc, project.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, project.UpdatedAt.Kind);
        await using var scope = _factory.Services.CreateAsyncScope();
        var workflow = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Workflows.IgnoreQueryFilters().SingleAsync(row => row.ProjectId == project.Id, ct);
        Assert.Equal("main", workflow.WorkflowId);
        Assert.Contains("\"id\": \"main\"", workflow.Document, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', workflow.Document);
        Assert.EndsWith("}\n", workflow.Document, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyName_Is400ValidationProblem(string name)
    {
        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto(name, null), TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Create_TooLong_Is400ValidationProblem()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/projects", new ProjectInputDto(new string('n', Project.MaxNameLength + 1), new string('d', Project.MaxDescriptionLength + 1)), TestContext.Current.CancellationToken);

        var errors = await AssertProblemAsync(response, "name");
        Assert.True(errors.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task Create_WithCategory_KeepsItTrimmed()
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto("Hello World", null, "  Demos "), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Demos", (await response.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Category);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Create_NoCategory_HasNone(string? category)
    {
        var ct = TestContext.Current.CancellationToken;

        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto("Hello World", null, category), ct);

        Assert.Null((await response.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Category);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Create_CategoryAtTheLimit_KeepsItWhole(string padding)
    {
        var ct = TestContext.Current.CancellationToken;
        var category = new string('c', Project.MaxCategoryLength);

        var response = await _client.PostAsJsonAsync("api/v1/projects", new ProjectInputDto("Hello World", null, padding + category + padding), ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(category, (await response.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Category);
    }

    [Fact]
    public async Task Create_CategoryTooLong_Is400ValidationProblem()
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/projects", new ProjectInputDto("Hello World", null, new string('c', Project.MaxCategoryLength + 1)), TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, "category");
    }

    [Fact]
    public async Task Update_Category_ChangesItAndClearsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Draft");

        var set = await _client.PutAsJsonAsync($"api/v1/projects/{id}", new ProjectInputDto("Draft", null, "Reports"), ct);
        var cleared = await _client.PutAsJsonAsync($"api/v1/projects/{id}", new ProjectInputDto("Draft", null, " "), ct);

        Assert.Equal("Reports", (await set.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Category);
        Assert.Null((await cleared.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Category);
        Assert.Null((await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", ct))!.Category);
    }

    [Fact]
    public async Task List_Search_MatchesTheDescriptionAndTheCategoryToo()
    {
        var ct = TestContext.Current.CancellationToken;
        var described = await CreateAsync(new ProjectInputDto("Alpha", "The weekly REPORT", null));
        var categorised = await CreateAsync(new ProjectInputDto("Beta", null, "Reports"));
        var other = await CreateAsync(new ProjectInputDto("Gamma", "Nothing to see", "Demos"));
        await SetUpdatedAtAsync(new() { [described] = new DateTime(2026, 1, 1), [categorised] = new DateTime(2026, 1, 2), [other] = new DateTime(2026, 1, 3) });

        var found = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects?search=report", ct))!;

        Assert.Equal([categorised, described], found.Items.Select(project => project.Id));
    }

    [Fact]
    public async Task Create_MalformedJson_Is400()
    {
        using var content = new StringContent("{\"name\":", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("api/v1/projects", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task List_WithSearch_FiltersCaseInsensitivelyNewestFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        var draft = await NeuRailAppFactory.CreateProjectAsync(_client, "Report draft");
        var summary = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var final = await NeuRailAppFactory.CreateProjectAsync(_client, "Final report");
        await SetUpdatedAtAsync(new() { [draft] = new DateTime(2026, 1, 1), [summary] = new DateTime(2026, 1, 2), [final] = new DateTime(2026, 1, 3) });

        var all = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects", ct))!;
        var found = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects?search=%20REPORT%20", ct))!;

        Assert.Equal(["Final report", "Summary", "Report draft"], all.Items.Select(project => project.Name));
        Assert.Equal((3, 1, ListPaging.DefaultPageSize), (all.Total, all.Page, all.PageSize));
        Assert.Equal([final, draft], found.Items.Select(project => project.Id));
        Assert.Equal(2, found.Total);
    }

    [Fact]
    public async Task List_SecondPage_ServesItsProjectsAndTheTotal()
    {
        var ids = await CreateProjectsAsync(5);

        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects?page=2&pageSize=2", TestContext.Current.CancellationToken))!;

        Assert.Equal([ids[2], ids[1]], page.Items.Select(project => project.Id));
        Assert.Equal((5, 2, 2), (page.Total, page.Page, page.PageSize));
    }

    [Fact]
    public async Task List_PagePastTheEnd_ServesTheLastPage()
    {
        var ids = await CreateProjectsAsync(3);

        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects?page=9&pageSize=2", TestContext.Current.CancellationToken))!;

        Assert.Equal([ids[0]], page.Items.Select(project => project.Id));
        Assert.Equal((3, 2), (page.Total, page.Page));
    }

    [Fact]
    public async Task List_NoProjects_IsAnEmptyFirstPage()
    {
        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects?page=4&pageSize=6", TestContext.Current.CancellationToken))!;

        Assert.Empty(page.Items);
        Assert.Equal((0, 1, 6), (page.Total, page.Page, page.PageSize));
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    public async Task List_BadPaging_Is400ValidationProblem(string query, string field)
    {
        var response = await _client.GetAsync($"api/v1/projects?{query}", TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task List_Widgets_AreNamedFromTheCatalogInTheOrderOfFirstUse()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        await SetWorkflowAsync(id, WorkflowDocument.MainId, Workflow("flowchemy.text-input", "flowchemy.llm-chat", "flowchemy.text-input", "acme.mystery"));
        await AddWorkflowAsync(id, "a-summary", Workflow("flowchemy.brief", "flowchemy.llm-chat"));

        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects", TestContext.Current.CancellationToken))!;

        Assert.Equal(
            [
                new ProjectWidgetDto("flowchemy.start", "Variables", "DataObject"), // stored as Text Input, which became Variables
                new ProjectWidgetDto("flowchemy.hub", "Hub", "Hub"), // stored as LLM Chat, which became the Hub (DEC-173)
                new ProjectWidgetDto("acme.mystery", "acme.mystery", null),
                new ProjectWidgetDto("flowchemy.brief", "Brief", "Assignment"),
            ],
            Assert.Single(page.Items).Widgets);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"id\":\"main\",\"name\":\"Main\",\"widgets\":null}")]
    [InlineData("{\"id\":\"main\",\"name\":\"Main\",\"widgets\":[null]}")]
    [InlineData("{\"id\":\"main\",\"name\":\"Main\",\"widgets\":[{\"id\":\"a\",\"type\":null,\"version\":1,\"position\":{\"x\":0,\"y\":0}}]}")]
    public async Task List_UnreadableWorkflow_ShowsNoWidgets(string document)
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Broken");
        await SetWorkflowAsync(id, WorkflowDocument.MainId, document);

        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects", TestContext.Current.CancellationToken))!;

        Assert.Empty(Assert.Single(page.Items).Widgets);
    }

    [Fact]
    public async Task List_WidgetWithoutAType_IsLeftOut()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Odd");
        await SetWorkflowAsync(id, WorkflowDocument.MainId, Workflow("", "flowchemy.brief"));

        var page = (await _client.GetFromJsonAsync<ProjectPageDto>("api/v1/projects", TestContext.Current.CancellationToken))!;

        Assert.Equal(["flowchemy.brief"], Assert.Single(page.Items).Widgets.Select(widget => widget.Type));
    }

    [Fact]
    public async Task Get_Project_ListsItsWidgets()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        await SetWorkflowAsync(id, WorkflowDocument.MainId, Workflow("flowchemy.brief"));

        var project = (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", TestContext.Current.CancellationToken))!;

        Assert.Equal([new ProjectWidgetDto("flowchemy.brief", "Brief", "Assignment")], project.Widgets);
    }

    [Fact]
    public async Task Update_Valid_RenamesAndClearsTheDescription()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Draft");
        await SetWorkflowAsync(id, WorkflowDocument.MainId, Workflow("flowchemy.text-input"));

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}", new ProjectInputDto("Final", "  "), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Variables", Assert.Single((await response.Content.ReadFromJsonAsync<ProjectDto>(ct))!.Widgets).Name);
        var project = (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", ct))!;
        Assert.Equal("Final", project.Name);
        Assert.Null(project.Description);
    }

    [Fact]
    public async Task Update_EmptyName_Is400()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Draft");

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}", new ProjectInputDto("", null), TestContext.Current.CancellationToken);

        await AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Delete_Existing_RemovesProjectFilesAndAudits()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Doomed");
        await _client.PostAsync($"api/v1/projects/{id}/files", FileApiTests.Upload("notes.md", "hi"u8.ToArray()), ct);

        var response = await _client.DeleteAsync($"api/v1/projects/{id}", ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/projects/{id}", ct)).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        Assert.False(await db.Files.IgnoreQueryFilters().AnyAsync(ct));
        Assert.True(await db.AuditEvents.IgnoreQueryFilters().AnyAsync(row => row.Type == AuditEventTypes.ProjectDeleted && row.Subject == "Doomed", ct));
    }

    [Fact]
    public async Task Get_Missing_Is404()
    {
        var response = await _client.GetAsync($"api/v1/projects/{Guid.Empty}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<Guid> CreateAsync(ProjectInputDto input)
    {
        var response = await _client.PostAsJsonAsync("api/v1/projects", input, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProjectDto>(TestContext.Current.CancellationToken))!.Id;
    }

    // A workflow document with one widget of each type, written the way the server stores workflows.
    private static string Workflow(params string[] types) => JsonSerializer.Serialize(
        new WorkflowDocument
        {
            Id = WorkflowDocument.MainId,
            Name = "Main",
            Widgets = [.. types.Select((type, index) => new WidgetNode { Id = $"w{index}", Type = type, Version = 1, Position = new Position(index * 100.0, 0) })],
        },
        NeuRailJsonContext.Default.WorkflowDocument);

    // Projects updated a day apart, oldest first, so the list order doesn't depend on the clock.
    private async Task<List<Guid>> CreateProjectsAsync(int count)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            ids.Add(await NeuRailAppFactory.CreateProjectAsync(_client, $"Project {i}"));
        }

        await SetUpdatedAtAsync(ids.Select((id, day) => (id, day)).ToDictionary(pair => pair.id, pair => new DateTime(2026, 1, 1).AddDays(pair.day)));
        return ids;
    }

    private Task SetWorkflowAsync(Guid projectId, string workflowId, string document) =>
        _factory.SetWorkflowDocumentAsync(projectId, document, workflowId);

    private async Task AddWorkflowAsync(Guid projectId, string workflowId, string document)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var main = await db.Workflows.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.ProjectId == projectId, TestContext.Current.CancellationToken);
        db.Workflows.Add(new ProjectWorkflow
        {
            Id = Guid.NewGuid(),
            WorkspaceId = main.WorkspaceId,
            ProjectId = projectId,
            WorkflowId = workflowId,
            Document = document,
            Version = 1,
            UpdatedAt = main.UpdatedAt,
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    // Fixed timestamps, so the order doesn't depend on the clock.
    private async Task SetUpdatedAtAsync(Dictionary<Guid, DateTime> updatedAt)
    {
        List<Guid> workspaces;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            workspaces = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters()
                .Select(project => project.WorkspaceId).Distinct().ToListAsync(TestContext.Current.CancellationToken);
        }

        foreach (var workspace in workspaces)
        {
            await _factory.ChangeInWorkspaceAsync(workspace, async db =>
            {
                foreach (var project in await db.Projects.ToListAsync(TestContext.Current.CancellationToken))
                {
                    project.UpdatedAt = updatedAt[project.Id];
                }
            });
        }
    }

    internal static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"No problem for '{field}': {errors}");
        return errors;
    }
}
