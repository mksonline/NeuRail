using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Serialization;
using NeuRail.Engine;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
            Node("hello", "flowchemy.text-input", new JsonObject { ["value"] = "World" }),
            Node("result", "flowchemy.text-output") with { Breakpoints = ["before"] },
        ],
        Links = [new Link("hello.text", "result.text")],
    };

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Paused");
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
        // DEC-091: the paused Text Output publishes under the title given at the pause.
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["title"] = "Edited" }), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Edited", (await run.NextAsync<ResultPublished>()).Title);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_Accepted_AuditsTheHashOfTheWorkflowAsItNowRuns()
    {
        // Security review, Iteration 4 close: run.started names the workflow the run started with; the edit gets its own
        // row with the hash of the edited workflow, so the audit shows what ran after the pause.
        await using var run = await StartAsync();
        await run.NextAsync<RunPaused>();

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["title"] = "Edited" }), Ct);
        await run.NextAsync<RunCompleted>();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var edited = Paused with { Widgets = [.. Paused.Widgets.Select(node => node.Id == "result" ? node with { Properties = new JsonObject { ["title"] = "Edited" } } : node)] };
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

        var response = await _client.PostAsJsonAsync($"api/v1/runs/{run.RunId}/continue-with-edits", new ContinueEditsDto(new JsonObject { ["title"] = new JsonArray(1, 2) }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(Ct);
        Assert.Contains("properties.title", problem!.Errors.Keys);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct)).StatusCode);
        Assert.Equal(RunStatus.Succeeded, (await run.NextAsync<RunCompleted>()).Status);
    }

    [Fact]
    public async Task ContinueWithEdits_ThatTheChecksBeforeARunRefuse_Is400AndTheRunStaysPaused()
    {
        // Security review, Iteration 3 close: an edit at a pause gets the checks the run got before it started, so it
        // can't name a credential (or a store, tool or query) the start would have refused.
        await _client.PostAsJsonAsync("api/v1/credentials", CredentialApiTests.Echo("Local Ollama"), Ct);
        var hello = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];
        var chat = hello.Widgets.Single(node => node.Type == "flowchemy.llm-chat");
        var workflow = hello with { Id = "main", Widgets = [.. hello.Widgets.Select(node => node == chat ? node with { Breakpoints = ["before"] } : node)] };
        await using var run = await StartAsync(workflow);
        Assert.Equal(chat.Id, (await run.NextAsync<RunPaused>()).WidgetId);
        var properties = (JsonObject)chat.Properties!.DeepClone();
        properties["credential"] = "Not there";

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
        var registry = _factory.Services.GetRequiredService<RunRegistry>();
        using var lease = registry.Reserve(workspaceId, userId)!;
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));
        lease.Attach("running", control);

        var response = await _client.PostAsJsonAsync("api/v1/runs/running/continue-with-edits", new ContinueEditsDto([]), Ct);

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
        var registry = _factory.Services.GetRequiredService<RunRegistry>();
        using var lease = registry.Reserve(workspaceId, "someone-else")!;
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));
        lease.Attach("their-run", control);

        var response = await _client.PostAsync("api/v1/runs/their-run/stop", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(control.Stopping.IsCancellationRequested);
    }

    [Theory]
    [InlineData("step")]
    [InlineData("step-into")]
    [InlineData("continue")]
    public async Task Command_RunThatIsNotPaused_Is409(string command)
    {
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        var registry = _factory.Services.GetRequiredService<RunRegistry>();
        using var lease = registry.Reserve(workspaceId, userId)!;
        using var control = new RunControl(TimeProvider.System, TimeSpan.FromMinutes(1));
        lease.Attach("running", control);

        var response = await _client.PostAsync($"api/v1/runs/running/{command}", null, Ct);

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
    public async Task Run_MoreControlledRunsThanTheCap_Is400()
    {
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        var registry = _factory.Services.GetRequiredService<RunRegistry>();
        var leases = Enumerable.Range(0, 3).Select(_ => registry.Reserve(workspaceId, userId)!).ToList();
        try
        {
            var response = await _client.PostAsJsonAsync(RunPath(), new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
            Assert.True(errors.TryGetProperty("stopAtBreakpoints", out _));
        }
        finally
        {
            leases.ForEach(lease => lease.Dispose());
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

        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        var registry = _factory.Services.GetRequiredService<RunRegistry>();
        var leases = Enumerable.Range(0, 3).Select(_ => registry.Reserve(workspaceId, userId)).ToList();
        Assert.All(leases, Assert.NotNull);
        leases.ForEach(lease => lease!.Dispose());
        Assert.Equal(0, registry.Count);
    }

    private static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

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
    private async Task<LiveRun> StartAsync(WorkflowDocument? workflow = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RunPath()) { Content = JsonContent.Create(new RunRequestDto(workflow ?? Paused, StopAtBreakpoints: true)) };
        var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var run = new LiveRun(response, new StreamReader(await response.Content.ReadAsStreamAsync(Ct)));
        run.RunId = (await run.NextAsync<RunStarted>()).RunId;
        return run;
    }

    private sealed class LiveRun(HttpResponseMessage response, StreamReader reader) : IAsyncDisposable
    {
        private readonly IAsyncEnumerator<string> _events = ServerSentEvents.ReadAsync(reader, Ct).GetAsyncEnumerator(Ct);

        public string RunId { get; set; } = string.Empty;

        /// <summary>Reads on to the next event of type <typeparamref name="T"/>.</summary>
        public async Task<T> NextAsync<T>()
            where T : RunEvent
        {
            while (await _events.MoveNextAsync())
            {
                if (JsonSerializer.Deserialize<RunEvent>(_events.Current, JsonSerializerOptions.Web) is T found)
                {
                    return found;
                }
            }

            throw new InvalidOperationException($"The stream ended before a {typeof(T).Name}.");
        }

        /// <summary>Reads the stream to its end, so the server has finished the request.</summary>
        public async Task EndAsync()
        {
            while (await _events.MoveNextAsync())
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _events.DisposeAsync();
            reader.Dispose();
            response.Dispose();
        }
    }
}
