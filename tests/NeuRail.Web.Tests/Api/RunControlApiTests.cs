using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Run control (R3.2, DEC-081): a paused run is held across requests, only its starter steps it, and a run that isn't
/// paused answers 409.
/// </summary>
public sealed class RunControlApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // hello → result, with a breakpoint before the result.
    private static WorkflowDocument Paused { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("hello", "flowchemy.start", new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Text", ["value"] = "World" }) }) with { Version = 2 },
            Node("result", "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2, Breakpoints = ["before"] },
        ],
        Links = [new Link("hello.text", "result.input")],
    };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateSampleProjectAsync(_client, "Paused");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Continue_PausedRun_GoesOnAndTheStreamReportsIt()
    {
        await using var run = await StartAsync();
        var paused = await run.NextAsync<RunPaused>();

        var response = await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(("result", "before"), (paused.WidgetId, paused.Breakpoint));
        Assert.Equal(ResumeKind.Continue, (await run.NextAsync<RunResumed>()).How);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_PausedBeforeAWidget_RunsItWithThem()
    {
        // DEC-091: the paused Brief passes on the text given at the pause.
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["brief"] = "Edited {input}" }), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Edited World", ((JsonElement)(await run.NextAsync<ResultPublished>()).Value!).GetString());
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_Accepted_AuditsTheHashOfTheWorkflowAsItNowRuns()
    {
        // Security review, Iteration 4 close: run.started names the workflow the run started with; the edit gets its own
        // row with the hash of the edited workflow, so the audit shows what ran after the pause.
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["brief"] = "Edited {input}" }), Ct);
        await run.NextAsync<RunCompleted>();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var edited = Paused with { Widgets = [.. Paused.Widgets.Select(node => node.Id == "result" ? node with { Properties = new JsonObject { ["brief"] = "Edited {input}" } } : node)] };
        await using var scope = _factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.Type == AuditEventTypes.RunEdited || row.Type == AuditEventTypes.RunStarted).ToListAsync(Ct);
        var row = Assert.Single(rows, row => row.Type == AuditEventTypes.RunEdited);
        var details = JsonDocument.Parse(row.Details!).RootElement;
        var startedHash = JsonDocument.Parse(Assert.Single(rows, row => row.Type == AuditEventTypes.RunStarted).Details!).RootElement.GetProperty("hash").GetString();
        Assert.Equal((run.RunId, "result", WorkflowHash.Of(edited)), (details.GetProperty("run").GetString(), details.GetProperty("widget").GetString(), details.GetProperty("hash").GetString()));
        Assert.Equal($"{_projectId}/main", row.Subject);
        Assert.NotEqual(startedHash, details.GetProperty("hash").GetString());
        Assert.DoesNotContain("Edited", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContinueWithEdits_InvalidProperties_Is400AndTheRunStaysPaused()
    {
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["brief"] = new JsonArray(1, 2) }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(Ct);
        Assert.Contains("properties.brief", problem!.Errors.Keys);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct)).StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_ThatTheChecksBeforeARunRefuse_Is400AndTheRunStaysPaused()
    {
        // Security review, Iteration 3 close: an edit at a pause gets the checks the run got before it started, so it
        // can't name an agent (or a store, tool or query) the start would have refused. The agent is named on the Agent
        // card since M37 (DEC-173; on LLM Chat before), so the pause and the edit are the card's.
        await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct);
        var hello = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];
        var chat = hello.Widgets.Single(node => node.Type == "flowchemy.agent");
        var workflow = hello with { Id = "main", Widgets = [.. hello.Widgets.Select(node => node == chat ? node with { Breakpoints = ["before"] } : node)] };
        await using var run = await StartAsync(workflow);
        Assert.Equal(chat.Id, (await run.NextAsync<RunPaused>()).WidgetId);
        var properties = (JsonObject)chat.Properties!.DeepClone();
        properties["agent"] = "Not there";

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(properties), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct)).StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_RunOfAnotherUser_Is404()
    {
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto([]), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task ContinueWithEdits_RunThatIsNotPaused_Is409()
    {
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        using var held = HeldRun.Hold(_factory.Services, workspaceId, userId);

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{held.RunId}/continue-with-edits", new ContinueEditsDto([]), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Stop_PausedRun_EndsItCancelledAndForgetsIt()
    {
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(RunStatus.Cancelled, (await run.NextAsync<RunCompleted>()).Status);
        await run.EndAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("step")]
    [InlineData("step-into")]
    [InlineData("continue")]
    [InlineData("stop")]
    public async Task Command_RunOfAnotherUserInAnotherWorkspace_Is404(string command)
    {
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var response = await other.PostAsync($"api/v1/runs/{run.RunId}/{command}", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Command_RunOfAnotherUserInTheSameWorkspace_Is404()
    {
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        using var theirs = HeldRun.Hold(_factory.Services, workspaceId, "someone-else");

        var response = await _client.PostAsync($"api/v1/runs/{theirs.RunId}/stop", null, Ct);
        var paused = await _client.PostAsync($"api/v1/runs/{theirs.RunId}/pause", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, paused.StatusCode);
        Assert.False(theirs.Control.Stopping.IsCancellationRequested);
        Assert.False(theirs.Job.Stopping.IsCancellationRequested);
    }

    [Theory]
    [InlineData("step")]
    [InlineData("step-into")]
    [InlineData("continue")]
    public async Task Command_RunThatIsNotPaused_Is409(string command)
    {
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        using var held = HeldRun.Hold(_factory.Services, workspaceId, userId);

        var response = await _client.PostAsync($"api/v1/runs/{held.RunId}/{command}", null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Command_UnknownRun_Is404()
    {
        var response = await _client.PostAsync($"api/v1/runs/{Guid.NewGuid():N}/step", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Command_WithoutAntiforgeryToken_Is400()
    {
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsync($"api/v1/runs/{Guid.NewGuid():N}/stop", null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Run_WithoutStopAtBreakpoints_DoesNotPause()
    {
        var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Paused), Ct);
        var events = await ReadAllAsync(response);

        Assert.DoesNotContain(events, runEvent => runEvent is RunPaused);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(events[^1]).Status);
    }

    [Fact]
    public async Task Run_MoreControlledRunsThanTheCap_WaitsItsTurnAndStartsWhenOneEnds()
    {
        // R8.17: until M31 the fourth run that stops at breakpoints was refused (400 on stopAtBreakpoints). A run over
        // a cap now waits its turn: it is accepted and says what it waits for, nothing of it runs, and it starts when
        // one of the three ends.
        var open = new List<LiveRun>();
        for (var index = 0; index < 3; index++)
        {
            var run = await StartAsync();
            await run.NextAsync<RunPaused>();
            open.Add(run);
        }

        await using var fourth = await LiveRun.OpenAsync(_client, RunPath(), new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        var waiting = (await RecordAsync(workspaceId, fourth.RunId)).Status;
        await _client.PostAsync($"api/v1/runs/{open[0].RunId}/stop", null, Ct);
        await open[0].EndAsync();
        var started = await fourth.NextAsync<RunStarted>();
        await fourth.NextAsync<RunPaused>();
        foreach (var run in open.Skip(1).Append(fourth))
        {
            await _client.PostAsync($"api/v1/runs/{run.RunId}/stop", null, Ct);
            await run.EndAsync();
        }

        Assert.Equal(RunWaits.UserControlled, fourth.Waits);
        Assert.Equal(RunRecordStatus.Queued, waiting);
        Assert.Equal(fourth.RunId, started.RunId);
        Assert.All(open, run => Assert.Null(run.Waits));
        foreach (var run in open)
        {
            await run.DisposeAsync();
        }
    }

    [Fact]
    public async Task Run_ThatEnds_ReleasesItsPlace()
    {
        await using (var run = await StartAsync())
        {
            await run.NextAsync<RunPaused>();
            await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
            await run.EndAsync();
        }

        // The cap's three places are all free again: three more runs that stop at breakpoints start at once.
        var queue = _factory.Services.GetRequiredService<RunQueue>();
        for (var index = 0; index < 3; index++)
        {
            await using var next = await StartAsync();
            await next.NextAsync<RunPaused>();
            Assert.Null(next.Waits);
        }

        foreach (var live in queue.Live())
        {
            queue.Stop(live);
        }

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

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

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

    // Starts a run that stops at breakpoints and reads its stream event by event while the test steps it.
    private Task<LiveRun> StartAsync(WorkflowDocument? workflow = null) =>
        LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(workflow ?? Paused, StopAtBreakpoints: true), Ct);
}
