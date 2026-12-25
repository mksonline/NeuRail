using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Hosting;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Run control and limits (R8.16 to R8.18, DEC-156): pause is a command on a run that runs, from any tab of its
/// starter; a run over a cap waits its turn and says so; and Executions shows where each live run is.
/// </summary>
public sealed class RunCapsApiTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private readonly HoldingChatClients _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;
    private Guid _projectId;

    public RunCapsApiTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // name → greeting → llm → result: the model step is held until the test lets it go.
    private static WorkflowDocument HelloWorld { get; } = WithAStepAfterTheModel(ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0]);

    private static WorkflowDocument WithAStepAfterTheModel(WorkflowDocument workflow) => workflow with
    {
        Widgets = [.. workflow.Widgets, Node("result", "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2 }],
        Links = [.. workflow.Links, new Link("llm.response", "result.input")],
    };

    // World → result.
    private static WorkflowDocument Plain { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("hello", "flowchemy.text-input", new JsonObject { ["value"] = "World" }),
            Node("result", "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2 },
        ],
        Links = [new Link("hello.text", "result.input")],
    };

    // The same, with a breakpoint before the output.
    private static WorkflowDocument Stops { get; } = Plain with
    {
        Widgets = [Plain.Widgets[0], Plain.Widgets[1] with { Breakpoints = [WidgetBase.BreakpointBefore] }],
    };

    private NeuRailLimits Limits => _factory.Services.GetRequiredService<NeuRailLimits>();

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
    public async Task Pause_RunThatRuns_WaitsBeforeItsNextWidgetAndAnotherTabContinuesIt()
    {
        // The demo of R8.16: pause in one tab, continue in another. The run didn't ask to stop at breakpoints.
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var otherTab = await _factory.SignInAsync("ada@neurail.test", Password);

        var paused = await _client.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        _model.Release();
        var waitsAt = await run.NextAsync<RunPaused>();
        var listed = await ListedAsync(_client, run.RunId);
        var again = await otherTab.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        var resumed = await otherTab.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
        var completed = await run.CompletedAsync();

        Assert.Equal(HttpStatusCode.NoContent, paused.StatusCode);
        Assert.Equal("result", waitsAt.WidgetId);
        Assert.Equal((RunStage.Running, true, true, null), (listed.Stage, listed.Paused, listed.CanStop, listed.Waits));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, resumed.StatusCode);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.Contains(run.Seen.OfType<WidgetSucceeded>(), done => done.WidgetId == "result");
    }

    [Fact]
    public async Task Pause_ByAnyoneButTheStarter_Is404AndTheRunGoesOn()
    {
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        using var stranger = await _factory.SignedInClientAsync("eve@neurail.test");

        var fromColleague = await colleague.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        var fromStranger = await stranger.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        _model.Release();
        var completed = await run.CompletedAsync();

        Assert.Equal(HttpStatusCode.NotFound, fromColleague.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, fromStranger.StatusCode);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.DoesNotContain(run.Seen, seen => seen is RunPaused);
    }

    [Fact]
    public async Task Pause_WithoutAntiforgeryToken_Is400AndTheRunGoesOn()
    {
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var forged = await _factory.SignInAsync("ada@neurail.test", Password);
        forged.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var refused = await forged.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        _model.Release();
        var completed = await run.CompletedAsync();

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.DoesNotContain(run.Seen, seen => seen is RunPaused);
    }

    [Fact]
    public async Task Pause_RunThatIsOverOrUnknown_Is404()
    {
        await using var run = await StartAsync(new RunRequestDto(Plain));
        await run.EndAsync();
        await IdleAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/runs/{Guid.NewGuid():N}/pause", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync($"api/v1/runs/{new string('a', 65)}/pause", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Pause_NoPlaceAmongTheRunsThatMayWait_Is409AndTheRunGoesOn()
    {
        // One of the user's runs already waits for them and holds their only such place: a pause would hold a second.
        Limits.MaxControlledRunsPerUser = 1;
        await using var waits = await StartAsync(new RunRequestDto(Stops, StopAtBreakpoints: true));
        await waits.NextAsync<RunPaused>();
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var refused = await _client.PostAsync($"api/v1/runs/{run.RunId}/pause", null, Ct);
        var problem = await refused.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        _model.Release();
        var completed = await run.CompletedAsync();
        await _client.PostAsync($"api/v1/runs/{waits.RunId}/continue", null, Ct);
        await waits.EndAsync();

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("The run can't be paused now.", problem!.Title);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.DoesNotContain(run.Seen, seen => seen is RunPaused);
    }

    [Fact]
    public async Task Run_OverTheUsersRunningCap_WaitsItsTurnAndStartsWhenTheFirstEnds()
    {
        // The demo of R8.17: a run over the cap waits its turn. Nothing of it runs while it waits.
        Limits.MaxRunningRunsPerUser = 1;
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var first = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        await using var second = await LiveRun.OpenAsync(_client, RunPath(), new RunRequestDto(Plain), Ct);
        var record = await RecordAsync(workspaceId, second.RunId);
        var listed = await ListedAsync(_client, second.RunId);
        var running = await ListedAsync(_client, first.RunId);
        var active = await _client.GetFromJsonAsync<ActiveRunDto>($"{RunPath()}/active", Ct);
        var paused = await _client.PostAsync($"api/v1/runs/{second.RunId}/pause", null, Ct);
        var eventsWhileItWaited = second.Seen.Count;
        _model.Release();
        await first.EndAsync();
        var started = await second.NextAsync<RunStarted>();
        var completed = await second.CompletedAsync();

        Assert.Null(first.Waits);
        Assert.Equal(RunWaits.User, second.Waits);
        Assert.Equal(RunRecordStatus.Queued, record.Status);
        Assert.Equal((RunStage.Queued, RunWaits.User, false, true), (listed.Stage, listed.Waits, listed.Paused, listed.CanStop));
        Assert.Equal((RunStage.Running, null, false, true), (running.Stage, running.Waits, running.Paused, running.CanStop));
        Assert.Equal((second.RunId, RunWaits.User), (active!.RunId, active.Waits));
        Assert.Equal(HttpStatusCode.Conflict, paused.StatusCode);
        Assert.Equal(0, eventsWhileItWaited);
        Assert.Equal(second.RunId, started.RunId);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
    }

    [Fact]
    public async Task Run_OverTheWorkspacesRunningCap_WaitsForTheWorkspaceAndAnotherWorkspaceStarts()
    {
        Limits.MaxRunningRunsPerWorkspace = 1;
        await using var first = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        using var stranger = await _factory.SignedInClientAsync("eve@neurail.test");
        var theirProject = await NeuRailAppFactory.CreateProjectAsync(stranger, "Theirs");

        await using var second = await LiveRun.OpenAsync(colleague, RunPath(), new RunRequestDto(Plain), Ct);
        await using var theirs = await LiveRun.StartAsync(stranger, $"api/v1/projects/{theirProject}/workflows/main/runs", new RunRequestDto(Plain), Ct);
        var theirEnd = await theirs.CompletedAsync();
        var seenByTheStarter = await ListedAsync(colleague, second.RunId);
        var seenByAColleague = await ListedAsync(_client, second.RunId);
        var seenByAStranger = await ListAsync(stranger);
        _model.Release();
        await first.EndAsync();
        var completed = await second.CompletedAsync();

        Assert.Equal(RunWaits.Workspace, second.Waits);
        Assert.Null(theirs.Waits);
        Assert.Equal(RunStatus.Succeeded, theirEnd.Status);

        // The workspace sees that the run waits and why; only its starter may stop it; another workspace sees nothing of it.
        Assert.Equal((RunWaits.Workspace, true), (seenByTheStarter.Waits, seenByTheStarter.CanStop));
        Assert.Equal((RunWaits.Workspace, false), (seenByAColleague.Waits, seenByAColleague.CanStop));
        Assert.DoesNotContain(seenByAStranger, each => each.Id == Guid.Parse(second.RunId) || each.Id == Guid.Parse(first.RunId));
        Assert.Equal(RunStatus.Succeeded, completed.Status);
    }

    [Fact]
    public async Task Run_OverTheServersRunningCap_WaitsForTheServer()
    {
        Limits.MaxRunningRuns = 1;
        await using var first = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var stranger = await _factory.SignedInClientAsync("eve@neurail.test");
        var theirProject = await NeuRailAppFactory.CreateProjectAsync(stranger, "Theirs");

        await using var theirs = await LiveRun.OpenAsync(stranger, $"api/v1/projects/{theirProject}/workflows/main/runs", new RunRequestDto(Plain), Ct);
        _model.Release();
        await first.EndAsync();
        var completed = await theirs.CompletedAsync();

        Assert.Equal(RunWaits.Server, theirs.Waits);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
    }

    [Fact]
    public async Task Run_ServerKeepsAllTheRunsItLetsWait_Is429AndNothingIsSaved()
    {
        (Limits.MaxRunningRunsPerUser, Limits.MaxWaitingRuns) = (1, 1);
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var first = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        await using var second = await LiveRun.OpenAsync(_client, RunPath(), new RunRequestDto(Plain), Ct);

        var refused = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Plain), Ct);
        var problem = await refused.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        var saved = 0;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => saved = await db.Runs.CountAsync(Ct));
        _model.Release();
        await first.EndAsync();
        await second.EndAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(problem!.Title));
        Assert.Equal(2, saved);
    }

    [Fact]
    public async Task Stop_RunThatWaitsItsTurn_EndsItCancelledAndNothingOfItRan()
    {
        Limits.MaxRunningRunsPerUser = 1;
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var first = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        await using var second = await LiveRun.OpenAsync(_client, RunPath(), new RunRequestDto(Plain), Ct);

        var stopped = await _client.PostAsync($"api/v1/runs/{second.RunId}/stop", null, Ct);
        var completed = await second.CompletedAsync();
        var record = await RecordAsync(workspaceId, second.RunId);
        var firstStillRuns = await ListedAsync(_client, first.RunId);
        _model.Release();
        await first.EndAsync();

        Assert.Equal(HttpStatusCode.NoContent, stopped.StatusCode);
        Assert.Equal(RunStatus.Cancelled, completed.Status);
        Assert.Equal(RunRecordStatus.Cancelled, record.Status);
        Assert.DoesNotContain(second.Seen, seen => seen is WidgetStarted);
        Assert.Equal(RunStage.Running, firstStillRuns.Stage);
    }

    [Fact]
    public async Task List_RunThatFinished_HasNothingOfTheQueueOnIt()
    {
        await using var run = await StartAsync(new RunRequestDto(Plain));
        await run.EndAsync();
        await IdleAsync();

        var listed = await ListedAsync(_client, run.RunId);

        Assert.Equal((RunStage.Finished, null, false, false), (listed.Stage, listed.Waits, listed.Paused, listed.CanStop));
    }

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private Task<LiveRun> StartAsync(RunRequestDto input) => LiveRun.StartAsync(_client, RunPath(), input, Ct);

    private static async Task<IReadOnlyList<RunSummaryDto>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<RunPageDto>("api/v1/runs?pageSize=50", Ct))!.Items;

    private static async Task<RunSummaryDto> ListedAsync(HttpClient client, string runId) =>
        Assert.Single(await ListAsync(client), each => each.Id == Guid.Parse(runId));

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

    private async Task<(Guid WorkspaceId, string UserId)> IdsAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<NeuRailUser>>().FindByEmailAsync(email);
        return (user!.WorkspaceId, user.Id);
    }
}
