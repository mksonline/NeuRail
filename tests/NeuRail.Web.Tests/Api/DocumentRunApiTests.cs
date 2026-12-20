using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Demo step 4 through the API (R3.3, R3.20, DEC-099): Document Writer keeps the Word, PDF and Markdown family in the
/// workspace and Save to Store puts it in the store in a final run, and only a <c>.draft.md</c> in a draft; the run request's mode and sample are checked; Check estimates a draft's cost.
/// </summary>
public sealed class DocumentRunApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument Report { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("text", "flowchemy.text-input", new JsonObject { ["value"] = "# Renewal risks\n\nTwo **clients** renew in March.\n\n| client | value |\n|---|---:|\n| Acme | 12000 |" }),
            Node("doc", "flowchemy.document-writer", new JsonObject { ["fileName"] = "renewal-risks", ["title"] = "Q3 risks" }, version: 2),
            Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Reports" }),
        ],
        Links = [new Link("text.text", "doc.text"), new Link("doc.wordFile", "save.files"), new Link("doc.pdfFile", "save.files"), new Link("doc.markdownFile", "save.files")],
    };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Reports");
        Directory.CreateDirectory(Path.Join(_factory.DocumentsDirectory, "Reports"));
        var store = new DocumentStoreInputDto("Reports", null, DocumentStoreKind.Local, "Documents", "Reports", false, true, null);
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("api/v1/document-stores", store, Ct)).StatusCode);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_Final_SavesTheWholeFamilyAsRealFiles()
    {
        var events = await RunAsync(new RunRequestDto(Report));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Equal(RunMode.Final, Assert.IsType<RunStarted>(events[0]).Mode);
        var folder = Path.Join(_factory.DocumentsDirectory, "Reports");
        Assert.Equal("PK"u8.ToArray(), (await File.ReadAllBytesAsync(Path.Join(folder, "renewal-risks.docx"), Ct))[..2]);
        Assert.Equal("%PDF"u8.ToArray(), (await File.ReadAllBytesAsync(Path.Join(folder, "renewal-risks.pdf"), Ct))[..4]);
        Assert.StartsWith("# Q3 risks", await File.ReadAllTextAsync(Path.Join(folder, "renewal-risks.md"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_Version1Workflow_IsUpgradedAndStillSavesToItsStore()
    {
        var old = Report with
        {
            Widgets = [Report.Widgets[0], Node("doc", "flowchemy.document-writer", new JsonObject { ["store"] = "$store:Reports", ["saveAs"] = "renewal-risks", ["title"] = "Q3 risks" })],
            Links = [new Link("text.text", "doc.text")],
        };

        var events = await RunAsync(new RunRequestDto(old));

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Contains(events, runEvent => runEvent is WidgetSucceeded { WidgetId: "doc-save" });
        Assert.True(File.Exists(Path.Join(_factory.DocumentsDirectory, "Reports", "renewal-risks.docx")));
    }

    [Fact]
    public async Task Run_Draft_SavesOnlyMarkdownUnderADraftName()
    {
        var events = await RunAsync(new RunRequestDto(Report) { Mode = RunMode.Draft });

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        var started = Assert.IsType<RunStarted>(events[0]);
        Assert.Equal((RunMode.Draft, 20, SampleStrategy.Smart), (started.Mode, started.Sample!.Share, started.Sample.Strategy));
        Assert.Equal(["renewal-risks.draft.md"], Directory.GetFiles(Path.Join(_factory.DocumentsDirectory, "Reports")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Run_PlanPreview_SavesNothing()
    {
        var events = await RunAsync(new RunRequestDto(Report) { Mode = RunMode.PlanPreview });

        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
        Assert.Contains(events, runEvent => runEvent is ResultPublished { Title: "Plan preview: no file made" });
        Assert.Contains(events, runEvent => runEvent is ResultPublished { Title: "Plan preview: nothing to save" });
        Assert.Empty(Directory.GetFiles(Path.Join(_factory.DocumentsDirectory, "Reports")));
    }

    [Fact]
    public async Task Run_BadSample_Is400()
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Report) { Mode = RunMode.Draft, Sample = new SampleOptions(25, SampleStrategy.Smart) }, Ct);

        await AssertProblemAsync(response, "sample");
    }

    [Fact]
    public async Task Run_UnknownMode_Is400()
    {
        var body = JsonSerializer.SerializeToNode(new RunRequestDto(Report), JsonSerializerOptions.Web)!.AsObject();
        body["mode"] = 7;

        var response = await _client.PostAsJsonAsync(RunPath(), body, Ct);

        await AssertProblemAsync(response, "mode");
    }

    [Fact]
    public async Task Run_DraftSignedOut_Is401()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync(RunPath(), new RunRequestDto(Report) { Mode = RunMode.Draft }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Run_DraftInAnotherWorkspacesProject_Is404()
    {
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync(RunPath(), new RunRequestDto(Report) { Mode = RunMode.Draft }, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Check_ModelStepInARepeatFrame_EstimatesTheDraftApart()
    {
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        var hello = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];
        var workflow = hello with
        {
            Widgets = [.. hello.Widgets, Node("rep", "flowchemy.repeat-until", new JsonObject { ["condition"] = "round >= 2", ["maxRounds"] = 4 })],
            Frames = [new Frame { Id = "f", Owner = "rep", Position = new Position(0, 0), Size = new CanvasSize(300, 200), Widgets = ["llm"] }],
        };

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(workflow), Ct);

        var estimate = (await response.Content.ReadFromJsonAsync<CheckResultDto>(JsonSerializerOptions.Web, Ct))!.Estimate;
        Assert.Equal(4, estimate.ModelCalls);
        Assert.Equal(1, estimate.Draft?.ModelCalls);
    }

    private static WidgetNode Node(string id, string type, JsonObject? properties = null, int version = 1) =>
        new() { Id = id, Type = type, Version = version, Position = new Position(0, 0), Properties = properties };

    private static async Task AssertProblemAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"No error for {field}: {errors}");
    }

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private async Task<List<RunEvent>> RunAsync(RunRequestDto request)
    {
        var response = await _client.PostAsJsonAsync(RunPath(), request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }
}
