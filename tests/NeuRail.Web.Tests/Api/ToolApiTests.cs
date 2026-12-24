using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Sensitivity = NeuRail.Core.Data.Sensitivity;
using ToolLanguage = NeuRail.Web.Client.Api.ToolLanguage;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The Tools endpoints and the run guards (Q14, DEC-033): administrators manage tools, every member reads them, a
/// project confirms each tool as it is now before its first run, and runs that break a safeguard never start.
/// </summary>
public sealed class ToolApiTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private readonly NeuRailAppFactory _factory = new() { ToolsEnabled = true };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Create_Valid_Returns201WithItsHash_AndAuditsWithoutTheScript()
    {
        var response = await _client.PostAsJsonAsync("api/v1/tools", Input(), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var tool = (await response.Content.ReadFromJsonAsync<ToolDto>(Ct))!;
        Assert.Equal(("Count", 64), (tool.Name, tool.ScriptHash.Length));
        Assert.Equal([new ToolPortDto("text", "The text")], tool.Inputs);
        var audit = await AuditAsync(AuditEventTypes.ToolCreated);
        Assert.Contains("Count", audit.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain("print", audit.Subject, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1st", "print(1)", "text", "PATH", "name")]
    [InlineData("Count", "", "text", "OPENAI_KEY", "script")]
    [InlineData("Count", "print(1)", "Bad_Name", "OPENAI_KEY", "inputs")]
    [InlineData("Count", "print(1)", "text", "LD_PRELOAD", "environment")]
    public async Task Create_BadInput_Is400OnItsField(string name, string script, string port, string variable, string field)
    {
        var input = Input(name: name, script: script) with
        {
            Inputs = [new ToolPortDto(port, null)],
            Environment = new Dictionary<string, string> { [variable] = "OpenAIKey" },
        };

        var response = await _client.PostAsJsonAsync("api/v1/tools", input, Ct);

        await ProjectApiTests.AssertProblemAsync(response, field);
    }

    [Fact]
    public async Task Create_SameName_Is400()
    {
        await CreateAsync();

        var response = await _client.PostAsJsonAsync("api/v1/tools", Input(name: "COUNT"), Ct);

        await ProjectApiTests.AssertProblemAsync(response, "name");
    }

    [Fact]
    public async Task Update_ChangesTheHash_ButNeverTheName()
    {
        var tool = await CreateAsync();

        var renamed = await _client.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input(name: "Other"), Ct);
        var changed = await _client.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input(script: "print(2)"), Ct);

        await ProjectApiTests.AssertProblemAsync(renamed, "name");
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tool.ScriptHash, (await changed.Content.ReadFromJsonAsync<ToolDto>(Ct))!.ScriptHash);
    }

    [Fact]
    public async Task Delete_Existing_Is204AndAudited()
    {
        var tool = await CreateAsync();

        var response = await _client.DeleteAsync($"api/v1/tools/{tool.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<List<ToolDto>>("api/v1/tools", Ct))!);
        await AuditAsync(AuditEventTypes.ToolDeleted);
    }

    [Fact]
    public async Task Member_ReadsButCannotManage()
    {
        var tool = await CreateAsync();
        var member = await MemberOfAdasWorkspaceAsync();

        Assert.Single((await member.GetFromJsonAsync<List<ToolDto>>("api/v1/tools", Ct))!);
        Assert.False((await member.GetFromJsonAsync<ToolsStatusDto>("api/v1/tools/status", Ct))!.IsAdministrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync("api/v1/tools", Input(name: "Other"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync($"api/v1/tools/{tool.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"api/v1/tools/{tool.Id}/test", new ToolTestDto(null), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("api/v1/environment", Ct)).StatusCode);
    }

    [Fact]
    public async Task OtherWorkspace_Is404()
    {
        var tool = await CreateAsync();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/tools/{tool.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"api/v1/tools/{tool.Id}/usage", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"api/v1/tools/{tool.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"api/v1/tools/{tool.Id}/test", new ToolTestDto(null), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations/pending", new ToolPendingDto(["Count"]), Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await other.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<List<ToolDto>>("api/v1/tools", Ct))!);
    }

    [Fact]
    public async Task Create_WithoutAntiforgeryToken_Is400()
    {
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync("api/v1/tools", Input(), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Confirm_CurrentHash_ClearsPending_AndAStaleHashIsRefused()
    {
        var tool = await CreateAsync();
        var pending = $"api/v1/projects/{_projectId}/tool-confirmations/pending";

        Assert.Single((await (await _client.PostAsJsonAsync(pending, new ToolPendingDto(["count", "Nope"]), Ct)).Content.ReadFromJsonAsync<List<ToolDto>>(Ct))!);
        var stale = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, new string('0', 64))]), Ct);
        var confirmed = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);
        var again = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);

        await ProjectApiTests.AssertProblemAsync(stale, "tools[0].scriptHash");
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (confirmed.StatusCode, again.StatusCode));
        Assert.Empty((await (await _client.PostAsJsonAsync(pending, new ToolPendingDto(["Count"]), Ct)).Content.ReadFromJsonAsync<List<ToolDto>>(Ct))!);
        Assert.Contains(tool.ScriptHash[..12], (await AuditAsync(AuditEventTypes.ToolConfirmed)).Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Confirm_ToolChangedLater_IsPendingAgain()
    {
        var tool = await CreateAsync();
        await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);

        await _client.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input(script: "print(2)"), Ct);

        var pending = await (await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations/pending", new ToolPendingDto(["Count"]), Ct)).Content.ReadFromJsonAsync<List<ToolDto>>(Ct);
        Assert.Single(pending!);
    }

    [Fact]
    public async Task Confirm_ToolSetToOnlyReadsLater_IsPendingAgain_AndRoundTrips()
    {
        var tool = await CreateAsync();
        await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);

        await _client.PutAsJsonAsync($"api/v1/tools/{tool.Id}", Input() with { OnlyReads = true }, Ct);

        var pending = await (await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations/pending", new ToolPendingDto(["Count"]), Ct)).Content.ReadFromJsonAsync<List<ToolDto>>(Ct);
        Assert.False(tool.OnlyReads);
        Assert.True(Assert.Single(pending!).OnlyReads);
        Assert.True(Assert.Single((await _client.GetFromJsonAsync<List<ToolDto>>("api/v1/tools", Ct))!).OnlyReads);
        Assert.Contains("only reads", (await AuditAsync(AuditEventTypes.ToolUpdated)).Subject, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_ListsTheProjectsThatNameTheTool()
    {
        var tool = await CreateAsync();
        await SaveAsync(Workflow(RunTool("Count")));

        var usage = await _client.GetFromJsonAsync<JsonElement>($"api/v1/tools/{tool.Id}/usage", Ct);

        Assert.Contains("Hello World", usage.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Environment_Administrator_SeesComponentsAndWhatNeedsThem()
    {
        await CreateAsync();
        await SaveAsync(Workflow(RunTool("Count")));

        var environment = (await _client.GetFromJsonAsync<EnvironmentDto>("api/v1/environment", Ct))!;

        var python = environment.Components.Single(component => component.Id == "python");
        Assert.True(python.Found);
        Assert.Contains("Run Tool", python.Widgets);
        Assert.Contains("Hello World / Main", python.Workflows);
        Assert.Contains("Document Loader", environment.Components.Single(component => component.Id == "ocr").Widgets);
        Assert.DoesNotContain(environment.Components, component => component.Command is { } command && command.Contains('/', StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_UnconfirmedTool_StopsWithFch5010_AndRunsOnceConfirmed()
    {
        var tool = await CreateAsync();
        var workflow = Workflow(RunTool("Count"));

        var before = await RunAsync(workflow);
        await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);
        var after = await RunAsync(workflow);

        Assert.Equal(IssueCodes.ToolNotConfirmed, Assert.Single(Refusal(before)).Code);
        Assert.Empty(before.OfType<WidgetStarted>());
        Assert.DoesNotContain(Issues(after), issue => issue.Code == IssueCodes.ToolNotConfirmed);
        Assert.NotEmpty(after.OfType<WidgetStarted>());
    }

    [Fact]
    public async Task Run_UnknownToolOrStore_StopsWithFch5012AndFch5013()
    {
        var events = await RunAsync(Workflow(RunTool("Nope"), Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Missing" })));

        var codes = Refusal(events).Select(issue => issue.Code).ToList();
        Assert.Contains(IssueCodes.ToolNotFound, codes);
        Assert.Contains(IssueCodes.StoreNotFound, codes);
        Assert.Equal(RunStatus.Failed, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Run_ConfidentialStoreIntoANetworkTool_StopsWithFch5009()
    {
        var store = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("Secret", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Confidential), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        var tool = await CreateAsync(Input() with { AllowNetwork = true });
        await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);
        var workflow = Workflow(Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }), RunTool("Count")) with
        {
            Links = [new Link("loader.documents", "tool.inputs")],
        };

        var events = await RunAsync(workflow);

        Assert.Contains(Refusal(events), issue => issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Empty(events.OfType<WidgetStarted>());
    }

    [Fact]
    public async Task Run_ConfidentialStoreSavedToAnotherStore_StopsWithFch5009()
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        await CreateStoreAsync("Shared", Sensitivity.Internal);
        var workflow = Workflow(
                Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }),
                Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Shared", ["path"] = "copy.md" })) with
        {
            Links = [new Link("loader.documents", "save.text")],
        };

        var events = await RunAsync(workflow);

        var issue = Assert.Single(Refusal(events), issue => issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Equal("widgets[1].properties.store", issue.Path);
        Assert.Contains("Shared", issue.Message, StringComparison.Ordinal);
        Assert.Empty(events.OfType<WidgetStarted>());
    }

    [Fact]
    public async Task Run_ConfidentialStoreSavedToAConfidentialStore_IsAllowed()
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        await CreateStoreAsync("Vault", Sensitivity.Confidential);
        var workflow = Workflow(
                Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }),
                Node("save", "flowchemy.save-to-store", new JsonObject { ["store"] = "$store:Vault", ["path"] = "copy.md" })) with
        {
            Links = [new Link("loader.documents", "save.text")],
        };

        var events = await RunAsync(workflow);

        Assert.DoesNotContain(Issues(events), issue => issue.Code == IssueCodes.ConfidentialToExternal);
    }

    [Fact]
    public async Task Run_ConfidentialContentThroughStepsAndARunVariable_StopsWithFch5009()
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        var workflow = Workflow(
            Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }),
            Node("keep", "flowchemy.set-variable", new JsonObject { ["name"] = "Copy", ["value"] = "steps.loader.documents" }),
            Node("send", "flowchemy.http-request", new JsonObject { ["url"] = "https://example.com/?q=$var:Copy" }));

        var events = await RunAsync(workflow);

        var issue = Assert.Single(Refusal(events), issue => issue.Code == IssueCodes.ConfidentialToExternal);
        Assert.Equal("widgets[2].properties.url", issue.Path);
    }

    [Fact]
    public async Task Run_ConfidentialStoreWithAnUnrelatedVariable_IsAllowed()
    {
        await CreateStoreAsync("Secret", Sensitivity.Confidential);
        var workflow = Workflow(
            Node("loader", "flowchemy.document-loader", new JsonObject { ["store"] = "$store:Secret" }),
            Node("keep", "flowchemy.set-variable", new JsonObject { ["name"] = "Topic", ["value"] = "'news'" }),
            Node("send", "flowchemy.http-request", new JsonObject { ["url"] = "https://example.com/?q=$var:Topic" }));

        var events = await RunAsync(workflow);

        Assert.DoesNotContain(Issues(events), issue => issue.Code == IssueCodes.ConfidentialToExternal);
    }

    private static IReadOnlyList<ValidationIssue> Refusal(List<RunEvent> events)
    {
        var completed = Assert.IsType<RunCompleted>(events[^1]);
        Assert.Equal(RunStatus.Failed, completed.Status);
        return completed.Issues;
    }

    private static IEnumerable<ValidationIssue> Issues(List<RunEvent> events) =>
        events.OfType<IssueRaised>().Select(raised => raised.Issue).Concat(events.OfType<RunCompleted>().SelectMany(completed => completed.Issues));

    private static ToolInputDto Input(string name = "Count", string script = "print(1)") =>
        new(name, "Counts words", ToolLanguage.Python, script, [new ToolPortDto("text", "The text")], [new ToolPortDto("result", null)]);

    private static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    private static WidgetNode RunTool(string tool) => Node("tool", "flowchemy.run-tool", new JsonObject { ["tool"] = tool });

    private static WorkflowDocument Workflow(params WidgetNode[] widgets) => HelloWorld with { Widgets = widgets, Links = [] };

    private async Task CreateStoreAsync(string name, Sensitivity sensitivity)
    {
        var response = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto(name, null, DocumentStoreKind.Uploaded, null, null, false, true, null, sensitivity), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<ToolDto> CreateAsync(ToolInputDto? input = null)
    {
        var response = await _client.PostAsJsonAsync("api/v1/tools", input ?? Input(), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ToolDto>(Ct))!;
    }

    private Task SaveAsync(WorkflowDocument workflow) =>
        _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(workflow));

    private async Task<HttpClient> MemberOfAdasWorkspaceAsync()
    {
        var member = await _factory.AddUserAsync("cat@neurail.test", Password, administrator: false);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
            var ada = await db.Users.SingleAsync(user => user.Email == "ada@neurail.test", Ct);
            var cat = await db.Users.SingleAsync(user => user.Id == member.Id, Ct);
            cat.WorkspaceId = ada.WorkspaceId;
            await db.SaveChangesAsync(Ct);
        }

        return await _factory.SignInAsync("cat@neurail.test", Password);
    }

    private async Task<AuditEvent> AuditAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().Where(entry => entry.Type == type).SingleAsync(Ct);
    }

    private async Task<List<RunEvent>> RunAsync(WorkflowDocument workflow)
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/runs", new RunRequestDto(workflow), Ct);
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

/// <summary>With tools turned off (the default), runs that use one stop with FCH5011 and the status says so.</summary>
public sealed class ToolsOffApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_ToolWhileToolsAreOff_StopsWithFch5011()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var hello = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];
        var workflow = hello with
        {
            Widgets = [new WidgetNode { Id = "tool", Type = "flowchemy.run-tool", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["tool"] = "Count" } }],
            Links = [],
        };

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow), Ct);

        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains(IssueCodes.ToolsDisabled, body, StringComparison.Ordinal);
        Assert.False((await _client.GetFromJsonAsync<ToolsStatusDto>("api/v1/tools/status", Ct))!.Enabled);
    }
}

/// <summary>
/// Where the server can't keep tools off the network (Windows), a tool without network permission still counts as one
/// with network for Confidential content (FCH5009).
/// </summary>
public sealed class ToolsWithoutIsolationApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ToolsEnabled = true, NetworkIsolation = false };
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _client = await _factory.SignedInClientAsync("ada@neurail.test");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Run_ConfidentialStoreIntoANoNetworkTool_StopsWithFch5009()
    {
        var projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        var store = await _client.PostAsJsonAsync(
            "api/v1/document-stores", new DocumentStoreInputDto("Secret", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Confidential), Ct);
        Assert.Equal(HttpStatusCode.Created, store.StatusCode);
        var created = await _client.PostAsJsonAsync(
            "api/v1/tools", new ToolInputDto("Count", null, ToolLanguage.Python, "print(1)", [new ToolPortDto("text", null)], [new ToolPortDto("result", null)]), Ct);
        var tool = (await created.Content.ReadFromJsonAsync<ToolDto>(Ct))!;
        Assert.False(tool.AllowNetwork);
        await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);
        var hello = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];
        var workflow = hello with
        {
            Widgets =
            [
                new WidgetNode { Id = "loader", Type = "flowchemy.document-loader", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["store"] = "$store:Secret" } },
                new WidgetNode { Id = "tool", Type = "flowchemy.run-tool", Version = 1, Position = new Position(0, 0), Properties = new JsonObject { ["tool"] = "Count" } },
            ],
            Links = [new Link("loader.documents", "tool.inputs")],
        };

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(workflow), Ct);

        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains(IssueCodes.ConfidentialToExternal, body, StringComparison.Ordinal);
        Assert.Contains("keep off the network", body, StringComparison.Ordinal);
    }
}
