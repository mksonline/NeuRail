using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using DocumentStoreKind = NeuRail.Web.Client.Api.DocumentStoreKind;
using Sensitivity = NeuRail.Core.Data.Sensitivity;
using ToolLanguage = NeuRail.Web.Client.Api.ToolLanguage;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// An Agent's run through the server (R7.6, R7.7, DEC-141): its tools get every guard of Run Tool, and what may change
/// something runs only after the person who started the run allowed exactly that call. The model follows a script and no
/// tool's script runs; the tools, their confirmation and the run are the server's own.
/// </summary>
public sealed class ApprovalApiTests : IAsyncLifetime
{
    private const string Note = "Call Zebediah back";
    private readonly ScriptedChatClient _model = new();
    private readonly FakeToolbox _ran = new();
    private readonly OnApprovalAudit _audit = new();
    private readonly NeuRailAppFactory _factory;
    private readonly Dictionary<string, ToolDto> _tools = [];
    private HttpClient _client = null!;
    private Guid _projectId;

    public ApprovalApiTests() => _factory = new() { ToolsEnabled = true, ChatClients = _model, ExtraServices = AddDoubles };

    private void AddDoubles(IServiceCollection services)
    {
        services.AddSingleton<IToolRunner>(_ran);
        services.ConfigureDbContext<NeuRailDbContext>(options => options.AddInterceptors(_audit));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Agents");
        await AssistantSeeds.EchoAsync(_client, "Local", Ct);
        await AddToolAsync("find_order", onlyReads: true);
        await AddToolAsync("add_note", onlyReads: false);
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_TheStarter_DecidesWhetherExactlyThisRuns(bool allow)
    {
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();
        Assert.Empty(_ran.Ran);

        var response = await AnswerAsync(_client, run.RunId, asked.Id, allow);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(allow ? ApprovalAnswer.Allowed : ApprovalAnswer.Refused, (await run.NextAsync<ApprovalAnswered>()).Answer);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
        Assert.Equal(("agent", "add_note", Note), (asked.WidgetId, asked.Name, asked.Inputs["text"]));
        Assert.Equal(allow ? 1 : 0, _ran.Ran.Count);
        Assert.All(_ran.Ran, ran => Assert.Equal(asked.Inputs, ran.Inputs));
    }

    [Fact]
    public async Task Answer_Given_IsAuditedAndNeitherAuditNorExecutionsKeepTheQuestionsValues()
    {
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();
        await AnswerAsync(_client, run.RunId, asked.Id, allow: true);
        await run.EndAsync();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var row = await db.AuditEvents.IgnoreQueryFilters().AsNoTracking().SingleAsync(each => each.Type == AuditEventTypes.RunApproval, Ct);
        var details = JsonDocument.Parse(row.Details!).RootElement;
        Assert.Equal(
            (run.RunId, "agent", "add_note", asked.Id, true, false),
            (details.GetProperty("run").GetString(), details.GetProperty("widget").GetString(), details.GetProperty("tool").GetString(), details.GetProperty("question").GetString(), details.GetProperty("allowed").GetBoolean(), details.GetProperty("tooLate").GetBoolean()));
        Assert.Equal($"{_projectId}/main", row.Subject);
        Assert.DoesNotContain("Zebediah", row.Details, StringComparison.Ordinal);
        var stored = JsonSerializer.Deserialize<List<RunEvent>>((await db.Runs.IgnoreQueryFilters().AsNoTracking().SingleAsync(Ct)).Events, JsonSerializerOptions.Web)!;
        Assert.Equal(new Dictionary<string, string> { ["text"] = string.Empty }, Assert.Single(stored.OfType<ApprovalRequested>()).Inputs);
    }

    [Fact]
    public async Task Asked_WhileTheQuestionIsOpen_TheLogOnDiskHoldsItsInputsAsNamesOnly()
    {
        // Security (review M30, R7.7): what a question shows is whole only for the person who answers. The run's log
        // is on disk before the question is announced, and it holds the stored form, as the run's record will: the
        // question's inputs are names without values (the call's own event keeps its masked, shortened ones).
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var chunks = await db.RunLogChunks.IgnoreQueryFilters().AsNoTracking().OrderBy(chunk => chunk.First).Select(chunk => chunk.Events).ToListAsync(Ct);
        await AnswerAsync(_client, run.RunId, asked.Id, allow: false);
        await run.EndAsync();

        Assert.Equal(Note, asked.Inputs["text"]);
        var logged = chunks.SelectMany(chunk => JsonSerializer.Deserialize<List<RunEvent>>(chunk, JsonSerializerOptions.Web)!).ToList();
        Assert.Equal(new Dictionary<string, string> { ["text"] = string.Empty }, Assert.IsType<ApprovalRequested>(logged[^1]).Inputs);
    }

    [Fact]
    public async Task Answer_AnyoneElse_Is404AndTheQuestionStaysOpen()
    {
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();
        var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cat@neurail.test");
        var stranger = await _factory.SignedInClientAsync("bob@neurail.test");

        var answers = new[] { await AnswerAsync(colleague, run.RunId, asked.Id, true), await AnswerAsync(stranger, run.RunId, asked.Id, true) };

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode));
        Assert.Empty(_ran.Ran);
        Assert.Equal(HttpStatusCode.NoContent, (await AnswerAsync(_client, run.RunId, asked.Id, false)).StatusCode);
        Assert.Equal(ApprovalAnswer.Refused, (await run.NextAsync<ApprovalAnswered>()).Answer);
        await run.EndAsync();
        Assert.Empty(_ran.Ran);
    }

    [Fact]
    public async Task Answer_SignedOutOrWithoutAntiforgeryToken_IsRefused()
    {
        var path = $"api/v1/runs/{Guid.NewGuid():N}/approvals/x";

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().PostAsJsonAsync(path, new ApprovalAnswerDto(true), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync(path, new ApprovalAnswerDto(true), Ct)).StatusCode);
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(path, new ApprovalAnswerDto(true), Ct)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Answer_StepContinueAnotherIdOrNothing_IsNoYes(bool stopAtBreakpoints)
    {
        AsksForANote();
        await using var run = await StartAsync(stopAtBreakpoints);
        if (stopAtBreakpoints)
        {
            await run.NextAsync<RunPaused>();
            Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct)).StatusCode);
        }

        var asked = await run.NextAsync<ApprovalRequested>();
        foreach (var command in new[] { "step", "step-into", "continue" })
        {
            Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsync($"api/v1/runs/{run.RunId}/{command}", null, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Conflict, (await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto([]), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AnswerAsync(_client, run.RunId, Guid.NewGuid().ToString("N"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/approvals/{asked.Id}", new JsonObject(), Ct)).StatusCode);
        Assert.Empty(_ran.Ran);

        await AnswerAsync(_client, run.RunId, asked.Id, false);
        Assert.Equal(ApprovalAnswer.Refused, (await run.NextAsync<ApprovalAnswered>()).Answer);
        Assert.Equal(HttpStatusCode.NotFound, await AfterTheRunAsync(run, asked.Id));
        Assert.Empty(_ran.Ran);
    }

    [Fact]
    public async Task Answer_AllowedAfterTheToolWasEdited_DoesntRunIt()
    {
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();

        // Another script, and confirmed by the project while the question waits: still not what this run was started with.
        var changed = await _client.PutAsJsonAsync($"api/v1/tools/{_tools["add_note"].Id}", Tool("add_note", onlyReads: false) with { Script = "print('something else')" }, Ct);
        await ConfirmAsync((await changed.Content.ReadFromJsonAsync<ToolDto>(Ct))!);
        await AnswerAsync(_client, run.RunId, asked.Id, true);
        await run.EndAsync();

        Assert.Empty(_ran.Ran);
        Assert.Contains("isn't confirmed for this project as it is now", run.Seen.OfType<ToolCallReported>().Last().Call.Result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answer_AuditCantBeWritten_IsNoAnswer()
    {
        AsksForANote();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();
        _audit.Before = () => throw new DbUpdateException("The disk is full.");

        Assert.Equal(HttpStatusCode.InternalServerError, (await AnswerAsync(_client, run.RunId, asked.Id, true)).StatusCode);
        Assert.Empty(_ran.Ran);

        _audit.Before = null;
        Assert.Equal(HttpStatusCode.NoContent, (await AnswerAsync(_client, run.RunId, asked.Id, false)).StatusCode);
        Assert.Equal(ApprovalAnswer.Refused, (await run.NextAsync<ApprovalAnswered>()).Answer);
        await run.EndAsync();
        Assert.Empty(_ran.Ran);
    }

    [Fact]
    public async Task Answer_RunStopsWhileItIsRecorded_IsRecordedAsTooLate()
    {
        AsksForANote();
        var (workspaceId, userId) = await IdsAsync();
        await using var run = await StartAsync();
        var asked = await run.NextAsync<ApprovalRequested>();
        _audit.Before = () => _factory.Services.GetRequiredService<RunQueue>().Find(workspaceId, userId, run.RunId)?.Control?.Stop();

        Assert.Equal(HttpStatusCode.Conflict, (await AnswerAsync(_client, run.RunId, asked.Id, true)).StatusCode);

        await run.EndAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(each => each.Type == AuditEventTypes.RunApproval).ToListAsync(Ct);
        Assert.Equal([false, true], rows.Select(row => JsonDocument.Parse(row.Details!).RootElement.GetProperty("tooLate").GetBoolean()).Order());
        Assert.Empty(_ran.Ran);
    }

    [Fact]
    public async Task Run_FromTheChatTab_AsksToo()
    {
        AsksForANote();
        await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Contracts", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Internal), Ct);
        var workflow = Workflow() with
        {
            Widgets =
            [
                .. Workflow().Widgets,
                Node("source", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Contracts" }),
                Node("chat", "flowchemy.chat", new JsonObject { ["credential"] = "Local", ["model"] = "scripted" }),
            ],
            Links = [.. Workflow().Links, new Link("source.knowledge", "chat.knowledge")],
        };
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(workflow, Chat: new ChatRequestDto("Add a note", [])), Ct);

        var asked = await run.NextAsync<ApprovalRequested>();
        await AnswerAsync(_client, run.RunId, asked.Id, true);
        await run.EndAsync();

        Assert.Single(_ran.Ran);
    }

    [Fact]
    public async Task Run_WithReuse_NeverSkipsAnAgentWithTools()
    {
        foreach (var _ in new[] { 1, 2 })
        {
            _model.Calls(("find_order", new Dictionary<string, object?> { ["text"] = "7" })).Says("Late.");
            await using var run = await StartAsync();
            await run.EndAsync();
            Assert.False(run.Seen.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "agent").FromCache);
        }

        Assert.Equal(2, _ran.Ran.Count);
    }

    [Fact]
    public async Task Run_ListedToolMissingOrUnconfirmed_NeverStarts()
    {
        await AddToolAsync("new_tool", onlyReads: true, confirm: false);
        await using var run = await StartAsync(tools: ["find_order", "new_tool", "nope"]);

        var completed = await run.NextAsync<RunCompleted>();

        Assert.Equal(RunStatus.Failed, completed.Status);
        // The tools are the agent's since M36 (DEC-172): what is wrong with one is said at the widget's agent, by the tool's name.
        Assert.Contains(completed.Issues, issue => issue is { Code: IssueCodes.ToolNotConfirmed, Path: "widgets[1].properties.agent" } && issue.Message.Contains("new_tool", StringComparison.Ordinal));
        Assert.Contains(completed.Issues, issue => issue is { Code: IssueCodes.ToolNotFound, Path: "widgets[1].properties.agent" } && issue.Message.Contains("nope", StringComparison.Ordinal));
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public async Task Run_ConfidentialTextToAnAgentWithANetworkTool_NeverStarts()
    {
        await _client.PostAsJsonAsync("api/v1/document-stores", new DocumentStoreInputDto("Secret", null, DocumentStoreKind.Uploaded, null, null, false, false, null, Sensitivity.Confidential), Ct);
        await AddToolAsync("send_mail", onlyReads: false, network: true);
        var workflow = Workflow("find_order", "send_mail");
        workflow = workflow with
        {
            Widgets = [.. workflow.Widgets, Node("loader", "flowchemy.data-source", new JsonObject { ["store"] = "$store:Secret" })],
            Links = [.. workflow.Links, new Link("loader.documents", "agent.context")],
        };
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(workflow), Ct);

        var issue = Assert.Single((await run.NextAsync<RunCompleted>()).Issues, each => each.Code == IssueCodes.ConfidentialToExternal);

        Assert.Equal("widgets[1].properties.agent", issue.Path);
        Assert.Contains("send_mail", issue.Message, StringComparison.Ordinal);
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public async Task Run_MoreOpenRunsThanTheCap_WaitsItsTurnAndCallsNoModelMeanwhile()
    {
        // R8.17: until M31 a run that may ask was refused (400 on document) while its starter had as many open as the
        // cap. It is now accepted and waits its turn: it says what it waits for, and nothing of it runs meanwhile.
        _factory.Services.GetRequiredService<NeuRail.Web.Hosting.NeuRailLimits>().MaxControlledRunsPerUser = 1;
        AsksForANote();
        await using var first = await StartAsync();
        var asked = await first.NextAsync<ApprovalRequested>();
        var called = _model.Requests.Count;

        await using var second = await LiveRun.OpenAsync(_client, RunPath(), new RunRequestDto(Workflow()), Ct);
        var calledWhileItWaited = _model.Requests.Count;
        await _client.PostAsync($"api/v1/runs/{second.RunId}/stop", null, Ct);
        await second.EndAsync();
        await AnswerAsync(_client, first.RunId, asked.Id, false);
        await first.EndAsync();

        Assert.Null(first.Waits);
        Assert.Equal(RunWaits.UserControlled, second.Waits);
        Assert.Equal(called, calledWhileItWaited);
        Assert.Equal(RunStatus.Cancelled, Assert.IsType<RunCompleted>(second.Seen[^1]).Status);
    }

    [Fact]
    public async Task Answer_RunThatAsksNothing_Is409()
    {
        var (workspaceId, userId) = await IdsAsync();
        using var held = HeldRun.Hold(_factory.Services, workspaceId, userId);

        Assert.Equal(HttpStatusCode.Conflict, (await AnswerAsync(_client, held.RunId, "x", true)).StatusCode);
    }

    [Fact]
    public async Task Check_AgentWithTools_CountsAModelCallPerStepAndCapsTheTokens()
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(Workflow()), Ct);

        var estimate = (await response.Content.ReadFromJsonAsync<CheckResultDto>(Ct))!.Estimate;

        Assert.Equal((4, 0, 50_000), (estimate.ModelCalls, estimate.ExternalCalls, estimate.OutputTokens));
    }

    [Fact]
    public async Task Check_AgentThatRanBefore_CountsWhatTheServerMeasured()
    {
        _model.Reply(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Nothing to do.")) { FinishReason = ChatFinishReason.Stop, Usage = new UsageDetails { InputTokenCount = 1234, OutputTokenCount = 56 } });
        await using (var run = await StartAsync())
        {
            await run.EndAsync();
        }

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(Workflow()), Ct);

        var estimate = (await response.Content.ReadFromJsonAsync<CheckResultDto>(Ct))!.Estimate;
        Assert.Equal((4, 1234, 56), (estimate.ModelCalls, estimate.InputTokens, estimate.OutputTokens));
    }

    [Fact]
    public async Task Check_BudgetsFarTooLarge_StillAnswers()
    {
        var workflow = Workflow();
        workflow.Widgets[1].Properties!["maxTokens"] = 2_000_000_000;
        workflow = workflow with { Widgets = [.. workflow.Widgets, workflow.Widgets[1] with { Id = "agent-2", Properties = (JsonObject)workflow.Widgets[1].Properties!.DeepClone() }] };

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/check", new CheckRequestDto(workflow), Ct);

        Assert.Equal(20_000_000, (await response.Content.ReadFromJsonAsync<CheckResultDto>(Ct))!.Estimate.OutputTokens);
    }

    [Fact]
    public async Task Usage_ToolInAList_NamesTheProject()
    {
        await _factory.SetWorkflowDocumentAsync(_projectId, NeuRail.Core.Serialization.WorkflowSerializer.Write(Workflow()));

        var usage = await _client.GetFromJsonAsync<JsonElement>($"api/v1/tools/{_tools["add_note"].Id}/usage", Ct);

        Assert.Contains("Agents", usage.ToString(), StringComparison.Ordinal);
    }

    private static ToolInputDto Tool(string name, bool onlyReads, bool network = false) =>
        new(name, $"Does {name}", ToolLanguage.Python, "print(1)", [new ToolPortDto("text", null)], [new ToolPortDto("result", null)]) { OnlyReads = onlyReads, AllowNetwork = network };

    // A question into an agent of three steps, with a breakpoint before it that only counts when the run stops at breakpoints.
    private static WorkflowDocument Workflow(params string[] tools) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("ask", "flowchemy.text-input", new JsonObject { ["value"] = "Please add a note" }),
            Node("agent", "flowchemy.agent", new JsonObject
            {
                ["credential"] = "Local",
                ["model"] = "scripted",
                ["tools"] = new JsonArray([.. (tools.Length == 0 ? ["find_order", "add_note"] : tools).Select(tool => (JsonNode)tool)]),
                ["maxSteps"] = 3,
            }) with { Breakpoints = ["before"] },
        ],
        Links = [new Link("ask.text", "agent.question")],
    };

    private void AsksForANote() => _model.Calls(("add_note", new Dictionary<string, object?> { ["text"] = Note })).Says("Finished.");

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private Task<LiveRun> StartAsync(bool stopAtBreakpoints = false, params string[] tools) =>
        LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(Workflow(tools), StopAtBreakpoints: stopAtBreakpoints), Ct);

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient client, string runId, string approvalId, bool allow) =>
        client.PostAsJsonAsync($"api/v1/runs/{runId}/approvals/{approvalId}", new ApprovalAnswerDto(allow), Ct);

    private async Task<HttpStatusCode> AfterTheRunAsync(LiveRun run, string approvalId)
    {
        await run.EndAsync();
        return (await AnswerAsync(_client, run.RunId, approvalId, true)).StatusCode;
    }

    private async Task AddToolAsync(string name, bool onlyReads, bool network = false, bool confirm = true)
    {
        var response = await _client.PostAsJsonAsync("api/v1/tools", Tool(name, onlyReads, network), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        _tools[name] = (await response.Content.ReadFromJsonAsync<ToolDto>(Ct))!;
        if (confirm)
        {
            await ConfirmAsync(_tools[name]);
        }
    }

    private Task<HttpResponseMessage> ConfirmAsync(ToolDto tool) =>
        _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/tool-confirmations", new ToolConfirmationDto([new(tool.Id, tool.ScriptHash)]), Ct);

    private async Task<(Guid WorkspaceId, string UserId)> IdsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>().FindByEmailAsync("ada@neurail.test");
        return (user!.WorkspaceId, user.Id);
    }

    // Acts just before an approval's audit record is saved.
    private sealed class OnApprovalAudit : SaveChangesInterceptor
    {
        public Action? Before { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AuditEvent>().Any(entry => entry.State == EntityState.Added && entry.Entity.Type == AuditEventTypes.RunApproval))
            {
                Before?.Invoke();
            }

            return ValueTask.FromResult(result);
        }
    }
}
