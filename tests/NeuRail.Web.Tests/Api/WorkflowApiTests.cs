using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The editor's endpoints: a project's workflow loaded and saved with optimistic concurrency (R1.14), and the widget
/// catalog (<c>GET /api/v1/widgets</c>).
/// </summary>
public sealed class WorkflowApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    /// <summary>
    /// Demo step 20's workflow: three Text Inputs into one Prompt Template through named inputs, with a reference.
    /// </summary>
    internal static WorkflowDocument NamedInputs() => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Text("greeting", "Hello"),
            Text("audience", "$var:Audience"),
            Text("tone", "cheerful"),
            new WidgetNode
            {
                Id = "template",
                Type = "flowchemy.prompt-template",
                Version = 1,
                Label = "Greeting prompt",
                Position = new Position(400, 100),
                Properties = new JsonObject { ["template"] = "Say {greeting} to {audience}, {tone}." },
                Inputs = new Dictionary<string, InputSettings>
                {
                    ["input"] = new() { Names = ["greeting", "audience", "tone"], Combine = InputCombine.MergeByName, IfSourceFails = SourceFailure.Stop },
                },
            },
        ],
        Links =
        [
            new Link("audience.text", "template.input") { Name = "audience" },
            new Link("greeting.text", "template.input") { Name = "greeting" },
            new Link("tone.text", "template.input") { Name = "tone" },
        ],
        Viewport = new Viewport(10, 20, 1.25),
    };

    [Fact]
    public async Task Get_NewProject_IsTheEmptyMainWorkflowAtVersion1()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        var workflow = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!;

        Assert.Equal(1, workflow.Version);
        Assert.Equal(DateTimeKind.Utc, workflow.UpdatedAt.Kind);
        Assert.Equal(("main", "Main"), (workflow.Document.Id, workflow.Document.Name));
        Assert.Empty(workflow.Document.Widgets);
    }

    [Fact]
    public async Task Save_ThenGet_KeepsWidgetsLinksNamesAndOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var before = (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", ct))!.UpdatedAt;

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs()), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<WorkflowSavedDto>(ct))!;
        Assert.Equal(2, saved.Version);
        var loaded = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!;
        Assert.Equal(2, loaded.Version);
        Assert.Equal(Core.Serialization.WorkflowSerializer.Write(NamedInputs()), Core.Serialization.WorkflowSerializer.Write(loaded.Document));
        Assert.Equal(["audience", "greeting", "tone"], loaded.Document.Links.Select(link => link.Name));
        Assert.Equal(InputCombine.MergeByName, loaded.Document.Widgets[3].Inputs!["input"].Combine);
        var project = (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", ct))!;
        Assert.True(project.UpdatedAt >= before);
        Assert.Contains(project.Widgets, widget => widget.Type == "flowchemy.prompt-template");
    }

    [Fact]
    public async Task Save_StoresTheCanonicalText()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs()), ct);

        await using var scope = _factory.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Workflows.IgnoreQueryFilters().SingleAsync(row => row.ProjectId == id, ct);
        Assert.Equal(Core.Serialization.WorkflowSerializer.Write(NamedInputs()), stored.Document);
        Assert.Contains("\"ifSourceFails\": \"stop\"", stored.Document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WithAStaleVersion_Is409AndKeepsTheNewerSave()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs()), ct);

        var response = await _client.PutAsJsonAsync(
            $"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, new WorkflowDocument { Id = "main", Name = "Older tab" }), ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Reload", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("detail").GetString(), StringComparison.Ordinal);
        var loaded = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!;
        Assert.Equal(("Main", 2), (loaded.Document.Name, loaded.Version));
    }

    [Fact]
    public async Task Save_TwiceAtOnceFromTheSameVersion_OnlyOneWins()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        var saves = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => _client.PutAsJsonAsync(
            $"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, new WorkflowDocument { Id = "main", Name = $"Tab {i}" }), ct)));

        Assert.Single(saves, response => response.StatusCode == HttpStatusCode.OK);
        Assert.All(saves.Where(response => response.StatusCode != HttpStatusCode.OK), response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        Assert.Equal(2, (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!.Version);
    }

    [Fact]
    public async Task Save_WithAnotherWorkflowId_Is400()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs() with { Id = "other" }), ct);

        await AssertProblemAsync(response, "document.id");
    }

    [Fact]
    public async Task Save_WithALinkToAnUndeclaredName_Is400WithItsPath()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var document = NamedInputs() with { Links = [new Link("greeting.text", "template.input") { Name = "mood" }] };

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, document), ct);

        await AssertProblemAsync(response, "document.links[0].name");
        Assert.Equal(1, (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!.Version);
    }

    [Fact]
    public async Task Save_WithDuplicateWidgetIds_Is400()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var document = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Text("a", "1"), Text("a", "2")] };

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, document), ct);

        await AssertProblemAsync(response, "document.widgets[1].id");
    }

    [Fact]
    public async Task Save_WithoutADocument_Is400()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new { version = 1 }, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Save_LargerThanTheImportLimit_IsRefusedAndChangesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var document = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [Text("big", new string('x', 70 * 1024))] };

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, document), ct);

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge });
        Assert.Equal(1, (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!.Version);
    }

    [Fact]
    public async Task Save_TextJustOverTheLimit_Is400TooLarge()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        // The request fits (compact JSON), but the canonical, indented text is over the limit.
        var widgets = Enumerable.Range(0, 400).Select(i => Text($"w{i}", "x")).ToList();
        var document = new WorkflowDocument { Id = "main", Name = "Main", Widgets = widgets };

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, document), ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("errors");
        Assert.Contains("limit", errors.GetProperty("document")[0].GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task UnknownOrTooLongWorkflowId_Is404(string method)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");

        foreach (var workflowId in new[] { "other", new string('a', 65) })
        {
            var path = $"api/v1/projects/{id}/workflows/{workflowId}";
            var response = method == "GET"
                ? await _client.GetAsync(path, ct)
                : await _client.PutAsJsonAsync(path, new WorkflowSaveDto(1, NamedInputs() with { Id = workflowId }), ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Workflows_OfAnotherWorkspace_Are404AndUnchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Ada's project");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/projects/{id}/workflows/main", ct)).StatusCode);
        var put = await other.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs()), ct);

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        var loaded = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!;
        Assert.Equal((1, 0), (loaded.Version, loaded.Document.Widgets.Count));
    }

    [Fact]
    public async Task Save_WithoutAntiforgeryToken_Is400AndChangesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var forged = await _factory.SignedInClientAsync("eve@neurail.test");
        forged.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, NamedInputs()), ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", ct))!.Version);
        Assert.Equal(HttpStatusCode.NotFound, (await forged.GetAsync($"api/v1/projects/{id}/workflows/main", ct)).StatusCode);
    }

    [Fact]
    public async Task Get_AStoredDocumentWithErrors_Is422WithoutDetails()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        await _factory.SetWorkflowDocumentAsync(id, "{ \"id\": \"main\" ");

        var response = await _client.GetAsync($"api/v1/projects/{id}/workflows/main", ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Widgets_ListsTheCatalogsDescriptors()
    {
        var widgets = (await _client.GetFromJsonAsync<WidgetDescriptor[]>("api/v1/widgets", TestContext.Current.CancellationToken))!;

        Assert.Equal(
            [
                "flowchemy.agent", "flowchemy.audio-narration", "flowchemy.brief", "flowchemy.calculate", "flowchemy.chart", "flowchemy.chat", "flowchemy.data-map", "flowchemy.data-source", "flowchemy.data-table", "flowchemy.document-loader", "flowchemy.document-writer", "flowchemy.doodle-video", "flowchemy.end", "flowchemy.extract", "flowchemy.for-each", "flowchemy.http-request", "flowchemy.if-else",
                "flowchemy.lead-agent", "flowchemy.llm-chat", "flowchemy.presentation", "flowchemy.prompt-template", "flowchemy.repeat-until", "flowchemy.run-tool", "flowchemy.save-to-store", "flowchemy.set-variable", "flowchemy.spreadsheet-writer", "flowchemy.start",
                "flowchemy.text-input", "flowchemy.text-output",
            ],
            widgets.Select(widget => widget.TypeId).Order(StringComparer.Ordinal));
        var template = widgets.Single(widget => widget.TypeId == "flowchemy.prompt-template");
        Assert.True(template.Inputs.Single().Multiple);
        Assert.Contains(template.Properties, property => property.Id == "template" && property.Default is not null);
    }

    private static WidgetNode Text(string id, string value) => new()
    {
        Id = id,
        Type = "flowchemy.text-input",
        Version = 1,
        Position = new Position(100, 100),
        Properties = new JsonObject { ["value"] = value },
    };

    private static async Task AssertProblemAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"No error for {field}: {errors}");
    }
}
