using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Api;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>Export, import with the issue report, and Duplicate (R1.16, R1.33, Q16).</summary>
public sealed class ProjectTransferApiTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 30, 15, TimeSpan.Zero);
    private readonly AdjustableTime _time = new(Now);
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;

    /// <summary>Initializes a new instance of the <see cref="ProjectTransferApiTests"/> class.</summary>
    public ProjectTransferApiTests() => _factory = new() { ImportBytes = 64 * 1024, Time = _time };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Import_HelloWorldWithItsCredential_CreatesTheProjectAndAuditsIt()
    {
        await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct);

        var result = await ImportAsync(Fixtures.Read(Fixtures.HelloWorld));

        Assert.Empty(result.Issues);
        var project = Assert.IsType<ProjectDto>(result.Project);
        Assert.Equal(("Hello World", "My first Flowchemy workflow"), (project.Name, project.Description));
        Assert.Equal(4, (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{project.Id}/workflows/main", Ct))!.Document.Widgets.Count);
        Assert.Equal(["Hello World"], await AuditSubjectsAsync(AuditEventTypes.ProjectImported));
    }

    [Fact]
    public async Task Import_MissingCredentialAndFile_WarnsWithPositionsAndWaitsForImportAnyway()
    {
        var text = Fixtures.Read(Fixtures.DocumentSummary);

        var first = await ImportAsync(text);
        var second = await ImportAsync(text, importAnyway: true);

        Assert.Null(first.Project);
        // The model is named by the file's agent since M36: a missing one is FCH5003 where it was FCH5001.
        Assert.Equal([IssueCodes.FileNotFound, IssueCodes.AssistantNotFound], first.Issues.Select(issue => issue.Code));
        Assert.All(first.Issues, issue => Assert.Equal(IssueSeverity.Warning, issue.Severity));
        var file = first.Issues[0];
        Assert.Equal(("workflows[0].widgets[0].properties.file", 32, 13), (file.Path, file.Line, file.Column));
        Assert.NotNull(second.Project);
        Assert.Equal(first.Issues, second.Issues);
        Assert.Equal(1, await ProjectCountAsync());
    }

    [Fact]
    public async Task Import_MisspeltWidgetType_IsAnErrorAtItsLineWithASuggestion()
    {
        var text = Fixtures.Read(Fixtures.HelloWorld).Replace("flowchemy.brief", "flowchemy.breif", StringComparison.Ordinal);

        var result = await ImportAsync(text, importAnyway: true);

        Assert.Null(result.Project);
        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.UnknownWidgetType);
        Assert.Equal((IssueSeverity.Error, "workflows[0].widgets[1].type", 44, 11), (issue.Severity, issue.Path, issue.Line, issue.Column));
        Assert.Contains("flowchemy.brief", issue.Recommendation, StringComparison.Ordinal);
        Assert.Equal(0, await ProjectCountAsync());
    }

    [Fact]
    public async Task Import_MoreProblemsThanTheLimit_ListsTheFirstAndSumsUpTheRest()
    {
        var widgets = new JsonArray([.. Enumerable.Range(0, 260).Select(i => (JsonNode)new JsonObject
        {
            ["id"] = $"w{i}",
            ["type"] = "flowchemy.nope",
            ["version"] = 1,
            ["position"] = new JsonObject { ["x"] = 0, ["y"] = 0 },
        })]);
        var text = new JsonObject
        {
            ["format"] = "flowchemy.project",
            ["formatVersion"] = 1,
            ["name"] = "Many problems",
            ["workflows"] = new JsonArray(new JsonObject { ["id"] = "main", ["name"] = "Main", ["widgets"] = widgets, ["links"] = new JsonArray() }),
        }.ToJsonString();

        var result = await ImportAsync(text, importAnyway: true);

        Assert.Null(result.Project);
        Assert.Equal(ProjectReadOptions.DefaultMaxIssues + 1, result.Issues.Count);
        Assert.Equal("There are 60 more problems, not listed.", result.Issues[^1].Message);
        Assert.Equal(IssueSeverity.Error, result.Issues[^1].Severity);
    }

    [Fact]
    public async Task Import_InvalidJson_ReportsTheParsersPosition()
    {
        var result = await ImportAsync("{\n  \"format\": \"flowchemy.project\",\n  oops\n}");

        var issue = Assert.Single(result.Issues);
        Assert.Equal((IssueCodes.InvalidJson, 3), (issue.Code, issue.Line));
        Assert.Null(result.Project);
    }

    [Fact]
    public async Task Import_LongerThanTheImportLimit_IsFch1004()
    {
        var text = Fixtures.Read(Fixtures.HelloWorld).Replace("My first Flowchemy workflow", new string('x', 70 * 1024), StringComparison.Ordinal);

        var result = await ImportAsync(text);

        Assert.Equal(IssueCodes.TooLargeOrTooDeep, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public async Task Import_DescriptionOverTheProjectLimit_IsAnErrorAtDescription()
    {
        var text = Fixtures.Read(Fixtures.HelloWorld).Replace("My first Flowchemy workflow", new string('x', Project.MaxDescriptionLength + 1), StringComparison.Ordinal);

        var result = await ImportAsync(text, importAnyway: true);

        var issue = Assert.Single(result.Issues, issue => issue.Severity == IssueSeverity.Error);
        Assert.Equal(("description", 6), (issue.Path, issue.Line));
    }

    [Fact]
    public async Task Import_EmptyText_Is400()
    {
        var response = await _client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(" "), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Import_WithoutAntiforgeryToken_Is400AndCreatesNothing()
    {
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(Fixtures.Read(Fixtures.HelloWorld), true), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await ProjectCountAsync());
    }

    [Fact]
    public async Task Import_WorkspaceAtItsProjectCap_IsAnError()
    {
        await _factory.ChangeInWorkspaceAsync(await WorkspaceIdAsync(), async db =>
        {
            for (var i = 0; i < ProjectEndpoints.MaxPerWorkspace; i++)
            {
                db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = $"P{i}", CreatedAt = Now.UtcDateTime, UpdatedAt = Now.UtcDateTime });
            }

            await db.SaveChangesAsync(Ct);
        });

        var result = await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true);

        Assert.Null(result.Project);
        Assert.Contains(result.Issues, issue => issue.Severity == IssueSeverity.Error && issue.Message.Contains("at most", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Export_Project_IsTheCanonicalFileWithSchemaStampAndName()
    {
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;

        var response = await _client.GetAsync($"api/v1/projects/{id}/export", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("hello-world.flowchemy.json", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var project = ProjectSerializer.Read(text).Project!;
        // The fixture carries the old Flowchemy $schema URL; the export writes the current one (DEC-062).
        Assert.Contains("mksonline/Flowchemy/", Fixtures.Read(Fixtures.HelloWorld), StringComparison.Ordinal);
        Assert.Equal(ProjectDocument.SchemaUrl, project.Schema);
        Assert.Equal("2026-12-10T09:30:15Z", project.ExportedAt);
        Assert.StartsWith("NeuRail ", project.ExportedBy, StringComparison.Ordinal);
        Assert.Equal(ProjectSerializer.Write(project), text);
    }

    [Fact]
    public async Task Export_Project_WritesProjectExportedToTheAuditLog()
    {
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;

        await _client.GetAsync($"api/v1/projects/{id}/export", Ct);

        Assert.Equal(["Hello World"], await AuditSubjectsAsync(AuditEventTypes.ProjectExported));
        Assert.Empty(await AuditSubjectsAsync(AuditEventTypes.ProjectExportRefused));
    }

    [Fact]
    public async Task Export_KeyTypedIntoAProperty_IsRefusedNamingTheWidgetAndPropertyNotTheValue()
    {
        const string key = "sk-abcdefghijklmnop1234";
        var file = Fixtures.Read(Fixtures.HelloWorld).Replace("\"value\": \"World\"", $"\"value\": \"{key}\"", StringComparison.Ordinal);
        Assert.Contains(key, file, StringComparison.Ordinal);
        var id = (await ImportAsync(file, importAnyway: true)).Project!.Id;

        var response = await _client.GetAsync($"api/v1/projects/{id}/export", Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.Contains(IssueCodes.SecretInProperty, body, StringComparison.Ordinal);
        using var problem = System.Text.Json.JsonDocument.Parse(body);
        Assert.Contains("the property \"rows\" holds what looks like a secret", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Contains("workflows[0].widgets[0].properties.rows", body, StringComparison.Ordinal);
        Assert.Equal(["Hello World"], await AuditSubjectsAsync(AuditEventTypes.ProjectExportRefused));
        Assert.Empty(await AuditSubjectsAsync(AuditEventTypes.ProjectExported));
    }

    [Fact]
    public async Task Export_KeyMovedToAReference_Works()
    {
        var file = Fixtures.Read(Fixtures.HelloWorld).Replace("\"value\": \"World\"", "\"value\": \"$var:greeting\"", StringComparison.Ordinal);
        var id = (await ImportAsync(file, importAnyway: true)).Project!.Id;

        var response = await _client.GetAsync($"api/v1/projects/{id}/export", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("$var:greeting", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportImportExport_IsIdenticalApartFromTheExportTime()
    {
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;
        var first = await _client.GetStringAsync($"api/v1/projects/{id}/export", Ct);
        _time.Advance(TimeSpan.FromHours(1));

        var copy = (await ImportAsync(first, importAnyway: true)).Project!.Id;
        var second = await _client.GetStringAsync($"api/v1/projects/{copy}/export", Ct);

        Assert.NotEqual(first, second);
        Assert.Equal(WithoutExportTime(first), WithoutExportTime(second));
    }

    [Fact]
    public async Task ExportImportExport_FlowShapesWithFrames_RoundTrip()
    {
        var imported = await ImportAsync(Fixtures.Read(Fixtures.FlowShapes));
        Assert.Empty(imported.Issues);
        var first = await _client.GetStringAsync($"api/v1/projects/{imported.Project!.Id}/export", Ct);
        _time.Advance(TimeSpan.FromHours(1));

        var copy = (await ImportAsync(first)).Project!.Id;
        var second = await _client.GetStringAsync($"api/v1/projects/{copy}/export", Ct);

        Assert.Equal(WithoutExportTime(first), WithoutExportTime(second));
        var frame = Assert.Single(ProjectSerializer.Read(second).Project!.Workflows[0].Frames!);
        Assert.Equal(("each", "line"), (frame.Owner, Assert.Single(frame.Widgets)));
    }

    [Theory]
    [InlineData(IssueCodes.FrameWidgetUnknown, "workflows[0].frames[0].widgets[0]", 15)]
    [InlineData(IssueCodes.FrameOverlap, "workflows[0].frames[1].widgets[0]", 18)]
    [InlineData(IssueCodes.DuplicateRunInput, "workflows[0].widgets[1].properties.rows", 12)]
    public async Task Import_BrokenFrameOrRunInput_IsAnErrorAtItsLine(string code, string path, int line)
    {
        var result = await ImportAsync(Fixtures.ReadBroken(code), importAnyway: true);

        Assert.Null(result.Project);
        var issue = Assert.Single(result.Issues, issue => issue.Code == code);
        Assert.Equal((IssueSeverity.Error, path, line), (issue.Severity, issue.Path, issue.Line));
    }

    [Fact]
    public async Task Import_FrameLinkThatDoesntFit_IsFch4010AtItsLine()
    {
        var text = Fixtures.Read(Fixtures.FlowShapes).Replace("\"from\": \"start.contracts\"", "\"from\": \"line.prompt\"", StringComparison.Ordinal);

        var result = await ImportAsync(text, importAnyway: true);

        var issue = Assert.Single(result.Issues, issue => issue.Code == IssueCodes.InvalidFrame);
        Assert.Equal(("workflows[0].links[0]", 86), (issue.Path, issue.Line));
    }

    [Fact]
    public async Task ExportImport_KeepsTheCategory()
    {
        var text = Fixtures.Read(Fixtures.HelloWorld).Replace(
            "\"description\": \"My first Flowchemy workflow\",", "\"description\": \"My first Flowchemy workflow\",\n  \"category\": \"Demos\",", StringComparison.Ordinal);
        var id = (await ImportAsync(text, importAnyway: true)).Project!.Id;

        var exported = ProjectSerializer.Read(await _client.GetStringAsync($"api/v1/projects/{id}/export", Ct)).Project!;

        Assert.Equal("Demos", (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{id}", Ct))!.Category);
        Assert.Equal("Demos", exported.Category);
    }

    [Fact]
    public async Task Export_WorkflowUsingACredentialWithASecret_HasOnlyTheCredentialName()
    {
        const string Secret = "sk-export-test-0123456789abcdef";
        await AssistantSeeds.OpenAiAsync(_client, "Local Ollama", Secret, Ct);
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld))).Project!.Id;

        var text = await _client.GetStringAsync($"api/v1/projects/{id}/export", Ct);

        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("api.example.test", text, StringComparison.Ordinal);
        // The file's agent names the assistant; until M36 the widget named it as its credential.
        Assert.Contains("\"assistant\": \"Local Ollama\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_StoredWorkflowWithErrors_Is422()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Broken");
        await _factory.SetWorkflowDocumentAsync(id, "{ \"id\": \"main\" ");

        var response = await _client.GetAsync($"api/v1/projects/{id}/export", Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Theory]
    [InlineData("Hello World", "hello-world.flowchemy.json")]
    [InlineData("  Café: Ölmühle!! ", "caf-lm-hle.flowchemy.json")]
    [InlineData("!!!", "project.flowchemy.json")]
    public void FileName_ProjectName_IsAPortableSlug(string name, string expected)
    {
        Assert.Equal(expected, ProjectTransferEndpoints.FileName(name));
    }

    [Fact]
    public void FileName_LongName_KeepsSixtyCharacters()
    {
        Assert.Equal(new string('a', 60) + ".flowchemy.json", ProjectTransferEndpoints.FileName(new string('a', 70)));
    }

    [Fact]
    public async Task Duplicate_ProjectWithAFile_CopiesTheWorkflowAndTheFileUnderNewIds()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        var upload = await _client.PostAsync($"api/v1/projects/{id}/files", FileApiTests.Upload("notes.md", "# Notes"u8.ToArray()), Ct);
        var file = (await upload.Content.ReadFromJsonAsync<StoredFileDto>(Ct))!;
        await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, Loader(file.Id.ToString())), Ct);

        var response = await _client.PostAsync($"api/v1/projects/{id}/duplicate", null, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var copy = (await response.Content.ReadFromJsonAsync<ProjectDto>(Ct))!;
        Assert.Equal("Summary (copy)", copy.Name);
        var files = (await _client.GetFromJsonAsync<StoredFileDto[]>($"api/v1/projects/{copy.Id}/files", Ct))!;
        var copied = Assert.Single(files);
        Assert.NotEqual(file.Id, copied.Id);
        Assert.Equal("notes.md", copied.FileName);
        var workflow = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{copy.Id}/workflows/main", Ct))!;
        Assert.Equal(copied.Id.ToString(), workflow.Document.Widgets[0].Properties!["file"]!["id"]!.GetValue<string>());
        Assert.Equal(file.Id.ToString(), (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", Ct))!
            .Document.Widgets[0].Properties!["file"]!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task Duplicate_LongName_StaysWithinTheNameLimit()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, new string('n', Project.MaxNameLength));

        var copy = (await (await _client.PostAsync($"api/v1/projects/{id}/duplicate", null, Ct)).Content.ReadFromJsonAsync<ProjectDto>(Ct))!;

        Assert.Equal(Project.MaxNameLength, copy.Name.Length);
        Assert.EndsWith(" (copy)", copy.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Duplicate_StoredWorkflowWithErrors_Is422AndCopiesNothing()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Broken");
        await _factory.SetWorkflowDocumentAsync(id, "{ \"id\": \"main\" ");

        var response = await _client.PostAsync($"api/v1/projects/{id}/duplicate", null, Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1, await ProjectCountAsync());
    }

    [Fact]
    public async Task Duplicate_FileContentLost_StillCopiesTheProject()
    {
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Summary");
        await _client.PostAsync($"api/v1/projects/{id}/files", FileApiTests.Upload("notes.md", "# Notes"u8.ToArray()), Ct);
        foreach (var path in Directory.EnumerateFiles(Path.Join(_factory.DataDirectory, "files"), "*", SearchOption.AllDirectories))
        {
            File.Delete(path);
        }

        var response = await _client.PostAsync($"api/v1/projects/{id}/duplicate", null, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var copy = (await response.Content.ReadFromJsonAsync<ProjectDto>(Ct))!;
        Assert.Empty((await _client.GetFromJsonAsync<StoredFileDto[]>($"api/v1/projects/{copy.Id}/files", Ct))!);
    }

    [Fact]
    public async Task ExportAndDuplicate_OfAnotherWorkspace_Are404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");
        var id = await NeuRailAppFactory.CreateProjectAsync(_client, "Ada's project");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/projects/{id}/export", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"api/v1/projects/{id}/duplicate", null, Ct)).StatusCode);
        Assert.Equal(1, await ProjectCountAsync());
    }

    [Fact]
    public async Task Import_IntoAnotherWorkspace_DoesNotSeeTheOtherWorkspacesCredentials()
    {
        await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync("api/v1/projects/import", new ImportDto(Fixtures.Read(Fixtures.HelloWorld)), Ct);

        var result = (await response.Content.ReadFromJsonAsync<ImportResultDto>(Ct))!;
        Assert.Equal(IssueCodes.AssistantNotFound, Assert.Single(result.Issues).Code);
    }

    [Fact]
    public async Task Import_Version1FileWidgets_UpgradesThemWithASaveToStoreEach()
    {
        var result = await ImportAsync(Fixtures.Read(Fixtures.StoreOutputsV1), importAnyway: true);

        Assert.Equal(8, result.Issues.Count(issue => issue.Code == IssueCodes.WidgetMigrated));
        var workflow = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{result.Project!.Id}/workflows/main", Ct))!.Document;
        var deck = workflow.Widgets.Single(node => node.Id == "deck");
        Assert.Equal((3, "steering-q3.pptx"), (deck.Version, deck.Properties!["fileName"]!.GetValue<string>()));
        Assert.False(deck.Properties.ContainsKey("saveAs"));
        Assert.Equal("Decks/steering-q3.pptx", workflow.Widgets.Single(node => node.Id == "deck-save").Properties!["path"]!.GetValue<string>());
        Assert.Contains(new Link("deck.deckFile", "deck-save.files"), workflow.Links);
        Assert.Equal(["savedPath"], workflow.Widgets.Single(node => node.Id == "deck-save").Result!.Outputs!.Keys);
    }

    [Fact]
    public async Task GetWorkflow_StoredAtVersion1_IsUpgradedWhenOpened()
    {
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;
        var old = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1)).Project!.Workflows[0];
        var saved = await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, old), Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var workflow = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", Ct))!.Document;

        // Presentation and Audio Narration went on to version 3 in M36 (their assistant is an agent).
        Assert.All(workflow.Widgets.Where(node => node.Type != "flowchemy.save-to-store"), node => Assert.Equal(node.Id is "deck" or "narration" ? 3 : 2, node.Version));
        Assert.Equal(5, workflow.Widgets.Count(node => node.Id.EndsWith("-save", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task GetWorkflow_StoredAtVersion1_ListsEachUpgradeAndTheStoredCopyChangesOnlyOnSave()
    {
        // R4.17: no version change is silent. Opening says what changed per widget, in the migration's words; the
        // stored copy is the version 1 document until the upgraded one is saved.
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;
        var old = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1)).Project!.Workflows[0];
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(1, old), Ct)).StatusCode);

        var opened = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", JsonSerializerOptions.Web, Ct))!;
        var storedAfterOpen = await StoredWorkflowAsync(id);
        var again = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", JsonSerializerOptions.Web, Ct))!;

        Assert.Equal(8, opened.Upgrades.Count);
        Assert.All(opened.Upgrades, note => Assert.Equal(IssueCodes.WidgetMigrated, note.Code));
        Assert.Equal(["deck-save", "video"], opened.Upgrades.Where(note => note.Message.Contains("was removed", StringComparison.Ordinal)).Select(note => note.Target?.WidgetId));
        Assert.All(opened.Upgrades.Where(note => !note.Message.Contains("was removed", StringComparison.Ordinal)), note =>
        {
            Assert.Equal(IssueCodes.WidgetMigrated, note.Code);
            Assert.Equal(IssueSeverity.Info, note.Severity);
            // Presentation and Audio Narration went on to version 3 in M36: their assistant is an agent (DEC-172).
            var version = note.Target?.WidgetId is "deck" or "narration" ? 3 : 2;
            Assert.Contains(note.Target?.WidgetId == "storyboard" ? "(flowchemy.text-input) is now flowchemy.start, version 2." : $"was version 1 and is now version {version}.", note.Message, StringComparison.Ordinal);
            Assert.Equal(version, opened.Document.Widgets.Single(node => node.Id == note.Target?.WidgetId).Version);
        });
        Assert.Contains(opened.Upgrades, note => note.Target?.WidgetId == "deck" && note.Message.Contains("Save to Store", StringComparison.Ordinal));
        Assert.Equal(WorkflowSerializer.Write(old), storedAfterOpen);
        Assert.Equal(8, again.Upgrades.Count);

        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"api/v1/projects/{id}/workflows/main", new WorkflowSaveDto(opened.Version, opened.Document), Ct)).StatusCode);
        var saved = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", JsonSerializerOptions.Web, Ct))!;

        Assert.Empty(saved.Upgrades);
        Assert.Equal(WorkflowSerializer.Write(opened.Document), await StoredWorkflowAsync(id));
    }

    [Fact]
    public async Task GetWorkflow_NothingToUpgrade_HasNoUpgradeNotes()
    {
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;

        var opened = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{id}/workflows/main", JsonSerializerOptions.Web, Ct))!;

        Assert.Empty(opened.Upgrades);
    }

    [Fact]
    public async Task Check_DocumentWithVersion1FileWidgets_ListsEachUpgrade()
    {
        // R4.17: Check lists what it upgraded before checking, in the migration's words, on the widget.
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;
        var old = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1)).Project!.Workflows[0];

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/workflows/main/check", new CheckRequestDto(old), Ct);
        var check = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;

        var notes = check.Issues.Where(item => item.Code == IssueCodes.WidgetMigrated).ToList();
        Assert.Equal(8, notes.Count);
        Assert.Contains(notes, note => note.Target?.WidgetId == "deck");
        Assert.Equal(5, check.Upgrades.Count); // The two Text Outputs have no newer version: they went.
    }

    [Fact]
    public async Task Check_UpgradeNotesAndManyIssues_StayWithinTheIssueCap()
    {
        // The upgrade notes count toward the cap, so a Check never answers with more than the cap and its one summary.
        var id = (await ImportAsync(Fixtures.Read(Fixtures.HelloWorld), importAnyway: true)).Project!.Id;
        var old = ProjectSerializer.Read(Fixtures.Read(Fixtures.StoreOutputsV1)).Project!.Workflows[0];
        var template = old.Widgets[0];
        var crowded = old with
        {
            Widgets = [.. old.Widgets, .. Enumerable.Range(0, ProjectReadOptions.Default.MaxIssues + 10).Select(number => template with { Id = $"newer{number}", Version = 99, Inputs = null })],
        };

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{id}/workflows/main/check", new CheckRequestDto(crowded), Ct);
        var check = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;

        Assert.Equal(ProjectReadOptions.Default.MaxIssues + 1, check.Issues.Count);
        Assert.Equal(IssueCodes.TooLargeOrTooDeep, check.Issues[^1].Code);
        Assert.Contains(check.Issues, item => item.Code == IssueCodes.WidgetMigrated);
    }

    [Fact]
    public async Task ImportAndCheck_WidgetSavedByANewerVersion_WarnWithFch3012()
    {
        // R4.17: a widget of a version this server doesn't have yet is read as it is, with a warning at import and at Check.
        var project = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!;
        var workflow = project.Workflows[0];
        var newer = workflow with { Widgets = [.. workflow.Widgets.Select((node, index) => index == 0 ? node with { Version = 7 } : node)] };
        var first = newer.Widgets[0];

        var imported = await ImportAsync(ProjectSerializer.Write(project with { Workflows = [newer] }), importAnyway: true);
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{imported.Project!.Id}/workflows/main/check", new CheckRequestDto(newer), Ct);
        var check = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!;
        var stored = (await _client.GetFromJsonAsync<WorkflowDto>($"api/v1/projects/{imported.Project.Id}/workflows/main", JsonSerializerOptions.Web, Ct))!;

        var atImport = Assert.Single(imported.Issues, issue => issue.Code == IssueCodes.WidgetNewerVersion);
        Assert.Equal(IssueSeverity.Warning, atImport.Severity);
        Assert.Equal("workflows[0].widgets[0]", atImport.Path);
        Assert.StartsWith($"Widget \"{first.Id}\" was saved by version 7 of ", atImport.Message, StringComparison.Ordinal);
        var atCheck = Assert.Single(check.Issues, item => item.Code == IssueCodes.WidgetNewerVersion);
        Assert.Equal(first.Id, atCheck.Target?.WidgetId);
        Assert.Equal(7, stored.Document.Widgets[0].Version);
        Assert.Empty(stored.Upgrades);
    }

    private async Task<string> StoredWorkflowAsync(Guid projectId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Workflows.IgnoreQueryFilters()
            .Where(row => row.ProjectId == projectId && row.WorkflowId == "main").Select(row => row.Document).SingleAsync(Ct);
    }

    private static string WithoutExportTime(string text) =>
        string.Join('\n', text.Split('\n').Where(line => !line.TrimStart().StartsWith("\"exportedAt\"", StringComparison.Ordinal)));

    internal static WorkflowDocument Loader(string fileId) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            new WidgetNode
            {
                Id = "loader",
                Type = "flowchemy.data-source",
                Version = 1,
                Position = new Position(0, 0),
                Properties = new JsonObject { ["file"] = new JsonObject { ["id"] = fileId, ["name"] = "notes.md" } },
            },
        ],
    };

    private async Task<ImportResultDto> ImportAsync(string text, bool importAnyway = false)
    {
        var response = await _client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(text, importAnyway), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportResultDto>(JsonSerializerOptions.Web, Ct))!;
    }

    private async Task<List<string?>> AuditSubjectsAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(row => row.Type == type).Select(row => row.Subject).ToListAsync(Ct);
    }

    private async Task<int> ProjectCountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters().CountAsync(Ct);
    }

    private async Task<Guid> WorkspaceIdAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.Where(user => user.Email == "ada@neurail.test").Select(user => user.WorkspaceId).SingleAsync(Ct);
    }
}
