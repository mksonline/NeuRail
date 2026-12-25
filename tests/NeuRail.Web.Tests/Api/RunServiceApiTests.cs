using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The run service (R8.8 to R8.11): a run is a request saved before anything runs, a worker runs it in the request's
/// workspace with the person of the request, closing the connection doesn't end it, and stop is a command for the
/// person who started it.
/// </summary>
public sealed class RunServiceApiTests : IAsyncLifetime
{
    private readonly HoldingChatClients _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;
    private Guid _projectId;

    public RunServiceApiTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    // $var:Audience → result: what it publishes depends on the workspace it runs in.
    private static WorkflowDocument Greets { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("hello", "flowchemy.text-input", new JsonObject { ["value"] = "$var:Audience" }),
            Node("result", "flowchemy.text-output"),
        ],
        Links = [new Link("hello.text", "result.text")],
    };

    // World → result.
    private static WorkflowDocument Plain { get; } = Greets with
    {
        Widgets = [Greets.Widgets[0] with { Properties = new JsonObject { ["value"] = "World" } }, Greets.Widgets[1]],
    };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Hello World");
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _model.Release();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Run_Accepted_IsSavedAsARequestBeforeItRunsAndFinishedInPlace()
    {
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld, UseCache: false, TargetWidgetId: "llm"));
        await _model.Entered;

        var waiting = await RecordAsync(workspaceId, run.RunId);
        var started = Assert.Single(await AuditAsync(AuditEventTypes.RunStarted));
        _model.Release();
        await run.EndAsync();
        var finished = await RecordAsync(workspaceId, run.RunId);

        Assert.Equal(RunRecordStatus.Running, waiting.Status);
        Assert.Equal((userId, true, RunTriggers.Editor), (waiting.StartedBy, waiting.StartedByAdministrator, waiting.Trigger));
        Assert.NotNull(waiting.WorkflowVersionId);
        var request = JsonDocument.Parse(waiting.Request!).RootElement;
        Assert.Equal((false, "llm"), (request.GetProperty("useCache").GetBoolean(), request.GetProperty("targetWidgetId").GetString()));
        Assert.Equal("llm", waiting.TargetWidgetId);
        Assert.Equal(userId, started.UserId);
        Assert.Equal(Guid.Parse(run.RunId), JsonDocument.Parse(started.Details!).RootElement.GetProperty("run").GetGuid());
        Assert.Equal(RunRecordStatus.Succeeded, finished.Status);
        Assert.Equal(waiting.WorkflowVersionId, finished.WorkflowVersionId);
        var events = JsonSerializer.Deserialize<List<RunEvent>>(finished.Events, JsonSerializerOptions.Web)!;
        Assert.Equal(run.RunId, Assert.IsType<RunStarted>(events[0]).RunId);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Run_ConnectionClosed_GoesOnToItsEndAndIsStored()
    {
        // R8.10: the page is gone, the run isn't. Before, closing the connection cancelled it.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        await run.DisposeAsync();
        var stillLive = _factory.Services.GetRequiredService<RunQueue>().Count;
        _model.Release();
        await IdleAsync();

        var record = await RecordAsync(workspaceId, run.RunId);
        Assert.Equal(1, stillLive);
        Assert.Equal(RunRecordStatus.Succeeded, record.Status);
        Assert.Contains("ECHO: Write a cheerful one-line hello to World.", record.Events, StringComparison.Ordinal);
        Assert.Single(await AuditAsync(AuditEventTypes.RunFinished));
    }

    [Fact]
    public async Task Stop_ARunningRunThatIsNotPaused_EndsItCancelled()
    {
        // R8.11: stop is a command on the run, for any run of the caller, not only one at a breakpoint.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var response = await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(RunStatus.Cancelled, (await run.NextAsync<RunCompleted>()).Status);
        await run.EndAsync();
        Assert.Equal(RunRecordStatus.Cancelled, (await RecordAsync(workspaceId, run.RunId)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Stop_ByAnyoneButTheStarter_Is404AndTheRunGoesOn()
    {
        var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        var stranger = await _factory.SignedInClientAsync("bob@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var fromColleague = await colleague.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);
        var fromStranger = await stranger.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);
        var asRecordId = await stranger.PostAsync($"api/v1/runs/{Guid.Parse(run.RunId)}/stop", null, Ct);
        _model.Release();

        Assert.Equal(HttpStatusCode.NotFound, fromColleague.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, fromStranger.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, asRecordId.StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Theory]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("not-a-run")]
    public async Task Stop_ARunThatIsNotLive_Is404(string runId)
    {
        var response = await _client.PostAsync($"api/v1/runs/{runId}/stop", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Stop_WithoutAntiforgeryToken_Is400AndTheRunGoesOn()
    {
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        var bare = await _factory.SignInAsync("ada@neurail.test", "correct horse battery");
        bare.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await bare.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);
        _model.Release();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task Run_BodyThatNamesItsOwnPrivileges_IsSavedWithTheCallersOnly()
    {
        // Security (R8.9): who runs, where and as what is read from the signed-in caller. A member who isn't an
        // administrator sends a body that claims the owner's id, another workspace and the administrator's role.
        var (workspaceId, ownerId) = await IdsAsync("ada@neurail.test");
        var member = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        var (_, memberId) = await IdsAsync("cy@neurail.test");
        var elsewhere = await _factory.AddUserAsync("bob@neurail.test", "correct horse battery");
        var body = JsonSerializer.SerializeToNode(new RunRequestDto(Plain), JsonSerializerOptions.Web)!.AsObject();
        body["startedBy"] = ownerId;
        body["userId"] = ownerId;
        body["startedByAdministrator"] = true;
        body["administrator"] = true;
        body["workspaceId"] = elsewhere.WorkspaceId;
        body["trigger"] = "schedule";
        body["actor"] = new JsonObject { ["userId"] = ownerId, ["administrator"] = true, ["trigger"] = "schedule" };

        var response = await member.PostAsJsonAsync(RunPath(), body, Ct);
        var events = await ReadAllAsync(response);

        var runId = Assert.IsType<RunStarted>(events[0]).RunId;
        var record = await RecordAsync(workspaceId, runId);
        Assert.Equal((memberId, false, RunTriggers.Editor), (record.StartedBy, record.StartedByAdministrator, record.Trigger));
        Assert.Equal(workspaceId, record.WorkspaceId);
        var started = Assert.Single(await AuditAsync(AuditEventTypes.RunStarted));
        Assert.Equal((memberId, workspaceId), (started.UserId, started.WorkspaceId));
        Assert.False(JsonDocument.Parse(started.Details!).RootElement.GetProperty("administrator").GetBoolean());
        await _factory.ChangeInWorkspaceAsync(elsewhere.WorkspaceId, async db => Assert.Empty(await db.Runs.ToListAsync(Ct)));
    }

    [Fact]
    public async Task Worker_RunsEachRequestInItsOwnWorkspace()
    {
        // R8.9: a run's queries are scoped to the workspace of its request. Ada's run waits on the model while Bob's
        // runs: each reads its own workspace's variable, and neither sees the other's.
        var bob = await _factory.SignedInClientAsync("bob@neurail.test");
        var bobsProject = await NeuRailAppFactory.CreateProjectAsync(bob, "Bob's");
        await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Audience", VariableKind.Static, "Ada's team"), Ct);
        await _client.PostAsJsonAsync("api/v1/variables", new VariableInputDto("OnlyAda", VariableKind.Static, "private"), Ct);
        await bob.PostAsJsonAsync("api/v1/variables", new VariableInputDto("Audience", VariableKind.Static, "Bob's team"), Ct);
        await using var held = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var bobs = await ReadAllAsync(await bob.PostAsJsonAsync(RunPath(bobsProject), new RunRequestDto(Greets), Ct));
        var adas = await ReadAllAsync(await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Greets), Ct));
        var reaching = await ReadAllAsync(await bob.PostAsJsonAsync(
            RunPath(bobsProject), new RunRequestDto(Greets with { Widgets = [Greets.Widgets[0] with { Properties = new JsonObject { ["value"] = "$var:OnlyAda" } }, Greets.Widgets[1]] }), Ct));
        _model.Release();

        Assert.Equal("Bob's team", ((JsonElement)Assert.Single(bobs.OfType<ResultPublished>()).Value!).GetString());
        Assert.Equal("Ada's team", ((JsonElement)Assert.Single(adas.OfType<ResultPublished>()).Value!).GetString());
        var refused = Assert.IsType<RunCompleted>(reaching[^1]);
        Assert.Equal(RunStatus.Failed, refused.Status);
        Assert.Equal(IssueCodes.VariableNotFound, Assert.Single(refused.Issues).Code);
        Assert.Equal(RunStatus.Succeeded, (await held.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task Run_AtTheUsersLiveRunCap_IsRefusedUntilOneEnds()
    {
        _factory.Services.GetRequiredService<NeuRailLimits>().MaxLiveRunsPerUser = 1;
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var refused = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Plain), Ct);
        _model.Release();
        await run.EndAsync();
        var accepted = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Plain), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("1 runs waiting or running", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>((await ReadAllAsync(accepted))[^1]).Status);

        // The refused run left no trace: two runs started, the first and the one after it.
        Assert.Equal(2, (await AuditAsync(AuditEventTypes.RunStarted)).Count);
    }

    [Fact]
    public async Task Delete_ARunThatStillRuns_Is409AndDeleteOlderLeavesIt()
    {
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        var id = Guid.Parse(run.RunId);

        var one = await _client.DeleteAsync($"api/v1/runs/{id}", Ct);
        var older = await _client.DeleteAsync($"api/v1/runs?before={Uri.EscapeDataString(DateTime.UtcNow.AddDays(1).ToString("O"))}", Ct);
        var listed = await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct);

        Assert.Equal(HttpStatusCode.Conflict, one.StatusCode);
        Assert.Equal(0, (await older.Content.ReadFromJsonAsync<RunsDeletedDto>(Ct))!.Deleted);
        Assert.Equal(RunStage.Running, Assert.Single(listed!.Items).Stage);
        Assert.Equal(RunRecordStatus.Running, (await RecordAsync(workspaceId, run.RunId)).Status);
        _model.Release();
        await run.EndAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/runs/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Run_WithAChatMessage_NeverSavesTheConversationWithItsRequest()
    {
        // Security (review M29, R2.7): the Chat message lives in memory with the run. The saved request never holds
        // it, while the run runs or after, so a server that dies mid-run leaves no conversation behind.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        var chat = new ChatRequestDto("a private question", [new ChatTurn("an earlier question", "an earlier answer")]);
        await using var run = await StartAsync(new RunRequestDto(HelloWorld, Chat: chat));
        await _model.Entered;

        var live = await RecordAsync(workspaceId, run.RunId);
        _model.Release();
        await run.EndAsync();
        var finished = await RecordAsync(workspaceId, run.RunId);

        Assert.Equal(RunRecordStatus.Running, live.Status);
        Assert.All([live.Request!, finished.Request!], request =>
        {
            Assert.DoesNotContain("private", request, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("earlier", request, StringComparison.OrdinalIgnoreCase);
            Assert.True(JsonDocument.Parse(request).RootElement.GetProperty("fromChat").GetBoolean());
        });
    }

    [Fact]
    public async Task Shutdown_ARunStillGoing_IsStoppedStoredAsInterruptedAndItsStreamSaysSo()
    {
        // R8.15 and review M29: runs stop when the application starts to stop, before the web server waits for the
        // open run streams, which end only with their runs.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        var database = new DbContextOptionsBuilder<NeuRailDbContext>()
            .UseSqlite(_factory.Services.GetRequiredService<IOptions<StorageOptions>>().Value.ConnectionString).Options;
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        // The whole server stops here, as it does on Ctrl+C: its services are gone once this returns to the test.
        _factory.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        var last = await run.NextAsync<RunCompleted>();
        await run.EndAsync();

        await using var db = new NeuRailDbContext(database, new FixedWorkspaceContext(workspaceId));
        var record = await db.Runs.AsNoTracking().SingleAsync(row => row.Id == Guid.Parse(run.RunId), Ct);
        Assert.Equal(RunStatus.Cancelled, last.Status);
        Assert.Equal(RunIssues.InterruptedCode, Assert.Single(last.Issues).Code);
        Assert.Equal(RunRecordStatus.Interrupted, record.Status);
        Assert.Equal("The server stopped or restarted while this ran, so it didn't finish.", record.Message);
    }

    [Fact]
    public async Task DeleteProject_WithARunStillGoing_StopsTheRunBeforeTheProjectGoes()
    {
        // Review M29: a deleted project's run doesn't go on calling models or writing files.
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var deleted = await _client.DeleteAsync($"api/v1/projects/{_projectId}", Ct);
        var live = _factory.Services.GetRequiredService<RunQueue>().Count;
        var last = await run.NextAsync<RunCompleted>();
        await run.EndAsync();

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, live);
        Assert.Equal(RunStatus.Cancelled, last.Status);
        Assert.Empty((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
    }

    private string RunPath(Guid? projectId = null) => $"api/v1/projects/{projectId ?? _projectId}/workflows/main/runs";

    private Task<LiveRun> StartAsync(RunRequestDto input) => LiveRun.StartAsync(_client, RunPath(), input, Ct);

    // Waits until no run waits or runs: a run whose connection was closed has nobody to tell when it ends.
    private async Task IdleAsync()
    {
        var queue = _factory.Services.GetRequiredService<RunQueue>();
        for (var attempt = 0; queue.Count > 0 && attempt < 500; attempt++)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Equal(0, queue.Count);
    }

    private async Task<RunRecord> RecordAsync(Guid workspaceId, string runId)
    {
        RunRecord? record = null;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => record = await db.Runs.AsNoTracking().SingleAsync(run => run.Id == Guid.Parse(runId), Ct));
        return record!;
    }

    private async Task<List<AuditEvent>> AuditAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.Type == type).OrderBy(row => row.OccurredAt).ThenBy(row => row.Id).ToListAsync(Ct);
    }

    private async Task<(Guid WorkspaceId, string UserId)> IdsAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>().FindByEmailAsync(email);
        return (user!.WorkspaceId, user.Id);
    }

    private static async Task<List<RunEvent>> ReadAllAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var events = new List<RunEvent>();
        await foreach (var data in ServerSentEvents.ReadAsync(reader, Ct))
        {
            events.Add(JsonSerializer.Deserialize<RunEvent>(data, JsonSerializerOptions.Web)!);
        }

        return events;
    }

    /// <summary>A chat model that isn't there until the test lets it be: the run's model step waits, so the run is live.</summary>
    private sealed class HoldingChatClients : IChatClientProvider
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes when a run has reached its model step.</summary>
        public Task Entered => _entered.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        /// <summary>Lets every waiting and later model step go on.</summary>
        public void Release() => _released.TrySetResult();

        public async Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken)
        {
            _entered.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            return new EchoChatClient();
        }
    }
}
