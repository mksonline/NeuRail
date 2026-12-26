using System.Data.Common;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static NeuRail.Web.Tests.Api.WorkflowNodes;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// The run log (R8.12 to R8.15): a run's events have positions and are kept while it runs; its starter follows it from
/// a position, live or after it ended, through one endpoint; a run cut by the server stopping says so.
/// </summary>
public sealed class RunLogApiTests : IAsyncLifetime
{
    private readonly HoldingChatClients _model = new();
    private readonly NeuRailAppFactory _factory;
    private HttpClient _client = null!;
    private Guid _projectId;

    public RunLogApiTests() => _factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, ChatClients = _model };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    // hello → result, with a breakpoint before the result.
    private static WorkflowDocument Paused { get; } = new()
    {
        Id = "main",
        Name = "Main",
        Widgets =
        [
            Node("hello", "flowchemy.text-input", new JsonObject { ["value"] = "World" }),
            Node("result", "flowchemy.brief", new JsonObject { ["brief"] = "{input}" }) with { Version = 2, Breakpoints = ["before"] },
        ],
        Links = [new Link("hello.text", "result.input")],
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
    public async Task Events_OfALiveRun_GiveWhatWasMissedThenWhatComes()
    {
        // R8.13: a second reader, as a reloaded page is, catches up and goes on to the end.
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var following = ReadAsync(_client, $"api/v1/runs/{run.RunId}/events?after=0");
        var fromThree = ReadAsync(_client, $"api/v1/runs/{run.RunId}/events?after=3");
        _model.Release();
        await run.EndAsync();
        var all = await following;
        var tail = await fromThree;

        Assert.Equal(run.Seen.Select(seen => seen.GetType()), all.Select(entry => entry.Event.GetType()));
        Assert.Equal(run.RunId, Assert.IsType<RunStarted>(all[0].Event).RunId);
        Assert.Equal(Enumerable.Range(1, all.Count), all.Select(entry => entry.Position));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(all[^1].Event).Status);
        Assert.Equal(all.Skip(3).Select(entry => entry.Position), tail.Select(entry => entry.Position));
    }

    [Fact]
    public async Task Events_OfAFinishedRun_ReplayWithTheSamePositions()
    {
        // R8.14: the same reader, the same positions, for a run that is over.
        _model.Release();
        var live = await ReadAsync(_client, RunPath(), new RunRequestDto(HelloWorld));
        var runId = Assert.IsType<RunStarted>(live[0].Event).RunId;

        var replay = await ReadAsync(_client, $"api/v1/runs/{runId}/events");
        var tail = await ReadAsync(_client, $"api/v1/runs/{Guid.Parse(runId)}/events?after={live.Count - 2}");
        var past = await ReadAsync(_client, $"api/v1/runs/{runId}/events?after={live.Count}");

        Assert.Equal(live.Select(entry => (entry.Position, entry.Event.GetType())), replay.Select(entry => (entry.Position, entry.Event.GetType())));
        Assert.Equal(Enumerable.Range(1, live.Count), live.Select(entry => entry.Position));
        Assert.Equal([live.Count - 1, live.Count], tail.Select(entry => entry.Position));
        Assert.IsType<RunCompleted>(tail[^1].Event);
        Assert.Empty(past);
    }

    [Fact]
    public async Task Events_LastEventIdHeader_IsWhereTheReaderLeftOff()
    {
        _model.Release();
        var live = await ReadAsync(_client, RunPath(), new RunRequestDto(HelloWorld));
        var runId = Assert.IsType<RunStarted>(live[0].Event).RunId;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/runs/{runId}/events");
        request.Headers.Add("Last-Event-ID", (live.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));

        var tail = await ReadAsync(await _client.SendAsync(request, Ct));

        Assert.Equal(live.Count, Assert.Single(tail).Position);
    }

    [Fact]
    public async Task Events_OfALiveRun_AreItsStartersOnly()
    {
        // Security (R8.13): live events hold a question's inputs whole, so only the starter follows a run live. A
        // colleague reads it once it is stored, as Executions shows it; another workspace never does.
        var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        var stranger = await _factory.SignedInClientAsync("bob@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var colleagueLive = await colleague.GetAsync($"api/v1/runs/{run.RunId}/events", Ct);
        var strangerLive = await stranger.GetAsync($"api/v1/runs/{run.RunId}/events", Ct);
        _model.Release();
        await run.EndAsync();
        var colleagueAfter = await ReadAsync(colleague, $"api/v1/runs/{run.RunId}/events");
        var strangerAfter = await stranger.GetAsync($"api/v1/runs/{run.RunId}/events", Ct);

        Assert.Equal(HttpStatusCode.NotFound, colleagueLive.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, strangerLive.StatusCode);
        Assert.IsType<RunCompleted>(colleagueAfter[^1].Event);
        Assert.Equal(HttpStatusCode.NotFound, strangerAfter.StatusCode);
    }

    [Fact]
    public async Task Events_OfALiveRun_HaveACapOnReadersAndAPlaceIsFreedWhenAReaderLeaves()
    {
        // Security (review M30): each reader of a live run holds a request until the run ends, so one run has a few.
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        var path = $"api/v1/runs/{run.RunId}/events";
        var readers = new List<HttpResponseMessage>();
        for (var reader = 0; reader < RunFeed.MaxReaders; reader++)
        {
            readers.Add(await _client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, Ct));
        }

        var over = await _client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, Ct);
        readers[0].Dispose();
        var again = HttpStatusCode.TooManyRequests;
        for (var attempt = 0; again == HttpStatusCode.TooManyRequests && attempt < 250; attempt++)
        {
            await Task.Delay(20, Ct);
            using var next = await _client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, Ct);
            again = next.StatusCode;
        }

        Assert.All(readers, reader => Assert.Equal(HttpStatusCode.OK, reader.StatusCode));
        Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again);
        _model.Release();
        await run.EndAsync();
        readers.ForEach(reader => reader.Dispose());
    }

    [Fact]
    public async Task Log_PastTheSizeCap_KeepsOnlyTheCountAndTheRunGoesOn()
    {
        // DEC-155: the log on disk holds at most MaxRunBytes of events; past that only the count goes on. The record
        // of a run too large to keep whole holds how it ended, and that event has the run's last position.
        await using var factory = new NeuRailAppFactory { ImportBytes = 64 * 1024, Settings = { ["Flowchemy:Limits:MaxRunBytes"] = "64" } };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(client, "Small");
        await using var run = await LiveRun.StartAsync(client, $"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);
        await run.NextAsync<RunPaused>();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var chunk = await db.RunLogChunks.IgnoreQueryFilters().AsNoTracking().SingleAsync(Ct);
        await client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
        await run.EndAsync();
        var replay = await ReadAsync(client, $"api/v1/runs/{run.RunId}/events");

        Assert.Equal(("[]", 1, run.Seen.TakeWhile(seen => seen is not RunPaused).Count() + 1), (chunk.Events, chunk.First, chunk.Count));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(run.Seen[^1]).Status);
        Assert.Equal(run.Seen.Count, Assert.Single(replay).Position);
        Assert.IsType<RunCompleted>(replay[0].Event);
    }

    [Fact]
    public async Task Log_ThatCanNotBeWritten_NeverStopsTheRunAndItsRecordIsWhole()
    {
        // DEC-155: the log on disk is for a server that stops. A log that can't be written is said once in the server's
        // log; the run goes on, its stream has every event and its record is written from memory at the end.
        await using var factory = new NeuRailAppFactory
        {
            ImportBytes = 64 * 1024,
            ExtraServices = services => services.ConfigureDbContext<NeuRailDbContext>(options => options.AddInterceptors(new NoRunLog())),
        };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(client, "No log");
        await using var run = await LiveRun.StartAsync(client, $"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);
        await run.NextAsync<RunPaused>();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var chunks = await db.RunLogChunks.IgnoreQueryFilters().CountAsync(Ct);
        await client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
        await run.EndAsync();
        var replay = await ReadAsync(client, $"api/v1/runs/{run.RunId}/events");

        Assert.Equal(0, chunks);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(run.Seen[^1]).Status);
        Assert.Equal(run.Seen.Select(seen => seen.GetType()), replay.Select(entry => entry.Event.GetType()));
    }

    [Fact]
    public async Task Log_WriteThatFailsTwice_IsMadeAgainAndNothingIsMissing()
    {
        // M31, a fault M30 left: one failed write turned the log on disk off for the rest of the run. A write that
        // fails is now made again with the next one, and only several failures in a row end it.
        var failing = new FailsAtFirst(RunLogWriter.MaxFailures - 1);
        await using var factory = new NeuRailAppFactory
        {
            ImportBytes = 64 * 1024,
            ExtraServices = services => services.ConfigureDbContext<NeuRailDbContext>(options => options.AddInterceptors(failing)),
        };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(client, "Busy");
        await using var run = await LiveRun.StartAsync(client, $"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);
        await run.NextAsync<RunPaused>();

        // The run waits at its pause: everything it has said so far reaches the disk once a write works.
        List<RunLogChunk> chunks = [];
        for (var attempt = 0; chunks.Sum(chunk => chunk.Count) < run.Seen.Count && attempt < 300; attempt++)
        {
            await Task.Delay(50, Ct);
            await using var scope = factory.Services.CreateAsyncScope();
            chunks = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().RunLogChunks.IgnoreQueryFilters().AsNoTracking().OrderBy(chunk => chunk.First).ToListAsync(Ct);
        }

        await client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
        await run.EndAsync();

        Assert.Equal(RunLogWriter.MaxFailures - 1, failing.Failed);
        Assert.Equal(1, chunks[0].First);
        Assert.Equal(run.Seen.TakeWhile(seen => seen is not RunPaused).Count() + 1, chunks.Sum(chunk => chunk.Count));
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(run.Seen[^1]).Status);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task Finish_WriteThatFails_IsTriedAgainSoTheRunNeverStaysRunning(int failures, bool whole)
    {
        // M31, a fault M30 left: a failed final write left the run marked Running until a restart. It is tried again
        // after a moment, and the last try keeps only how the run ended.
        var failing = new FailsTheRunsEnd(failures);
        await using var factory = new NeuRailAppFactory
        {
            ImportBytes = 64 * 1024,
            ExtraServices = services => services.ConfigureDbContext<NeuRailDbContext>(options => options.AddInterceptors(failing)),
        };
        var client = await factory.SignedInClientAsync("ada@neurail.test");
        var projectId = await NeuRailAppFactory.CreateProjectAsync(client, "Busy");
        await using var run = await LiveRun.StartAsync(client, $"api/v1/projects/{projectId}/workflows/main/runs", new RunRequestDto(Paused), Ct);
        await run.EndAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var record = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Runs.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == Guid.Parse(run.RunId), Ct);
        var stored = RunHistory.ReadEvents(record.Events);

        Assert.Equal(failures, failing.Failed);
        Assert.Equal(RunRecordStatus.Succeeded, record.Status);
        Assert.Equal(run.Seen.Count, record.EventCount);
        Assert.Equal(RunStatus.Succeeded, Assert.IsType<RunCompleted>(stored[^1]).Status);
        Assert.Equal(whole, stored.Count == run.Seen.Count);
        Assert.Equal(whole, record.Labels != "{}");
    }

    [Fact]
    public async Task Recovery_WhileAnotherServerHoldsTheData_MarksNothing()
    {
        // Security (review M30): a second server started on the same data by mistake must not mark the first one's
        // live runs. This server holds the data directory's lock; a second recovery finds it held.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;
        using var second = ActivatorUtilities.CreateInstance<RunRecovery>(_factory.Services);

        await second.StartAsync(Ct);

        RunRecord? record = null;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => record = await db.Runs.AsNoTracking().SingleAsync(row => row.Id == Guid.Parse(run.RunId), Ct));
        Assert.Equal(RunRecordStatus.Running, record!.Status);
        Assert.Empty(await AuditAsync(AuditEventTypes.RunFinished));
        _model.Release();
        await run.EndAsync();
    }

    [Theory]
    [InlineData("api/v1/runs/00000000000000000000000000000000/events", HttpStatusCode.NotFound)]
    [InlineData("api/v1/runs/not-a-run/events", HttpStatusCode.NotFound)]
    [InlineData("api/v1/runs/00000000000000000000000000000000/events?after=-1", HttpStatusCode.BadRequest)]
    public async Task Events_UnknownRunOrPosition_IsRefused(string path, HttpStatusCode expected)
    {
        var response = await _client.GetAsync(path, Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Active_FindsTheCallersLiveRunOfTheWorkflowAndNobodyElses()
    {
        // R8.13: a reloaded editor asks for its run. Nobody else's run answers, in the same workspace or another.
        var colleague = await _factory.MemberOfAsync("ada@neurail.test", "cy@neurail.test");
        var stranger = await _factory.SignedInClientAsync("bob@neurail.test");
        var path = $"api/v1/projects/{_projectId}/workflows/main/runs/active";
        var before = await _client.GetAsync(path, Ct);
        await using var run = await StartAsync(new RunRequestDto(HelloWorld));
        await _model.Entered;

        var mine = await _client.GetFromJsonAsync<ActiveRunDto>(path, Ct);
        var colleagues = await colleague.GetAsync(path, Ct);
        var strangers = await stranger.GetAsync(path, Ct);
        var otherWorkflow = await _client.GetAsync($"api/v1/projects/{_projectId}/workflows/other/runs/active", Ct);
        _model.Release();
        await run.EndAsync();
        var after = await _client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.NoContent, before.StatusCode);
        Assert.Equal(run.RunId, mine!.RunId);
        Assert.Equal(HttpStatusCode.NoContent, colleagues.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, strangers.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherWorkflow.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, after.StatusCode);
    }

    [Fact]
    public async Task Log_WhileARunWaitsAtAPause_IsOnDiskAndFoldedIntoTheRecordAtTheEnd()
    {
        // R8.12: the events up to the pause are in the run's log before the run waits; when the run ends they are in
        // its record and the log rows are gone.
        var (workspaceId, _) = await IdsAsync("ada@neurail.test");
        await using var run = await LiveRun.StartAsync(_client, RunPath(), new RunRequestDto(Paused, StopAtBreakpoints: true), Ct);
        await run.NextAsync<RunPaused>();
        var id = Guid.Parse(run.RunId);

        var (chunks, counted) = await LogAsync(workspaceId, id);
        await _client.PostAsync($"api/v1/runs/{run.RunId}/continue", null, Ct);
        await run.EndAsync();
        var (left, total) = await LogAsync(workspaceId, id);

        var logged = chunks.SelectMany(chunk => JsonSerializer.Deserialize<List<RunEvent>>(chunk.Events, JsonSerializerOptions.Web)!).ToList();
        Assert.Equal(run.Seen.TakeWhile(seen => seen is not RunPaused).Count() + 1, logged.Count);
        Assert.IsType<RunStarted>(logged[0]);
        Assert.IsType<RunPaused>(logged[^1]);
        Assert.Equal(logged.Count, counted);
        Assert.Equal(Enumerable.Range(1, logged.Count), chunks.SelectMany(chunk => Enumerable.Range(chunk.First, chunk.Count)));
        Assert.Empty(left);
        Assert.Equal(run.Seen.Count, total);
    }

    [Fact]
    public async Task Recovery_ARunTheServerStoppedWith_IsInterruptedKeepsItsLogAndSaysSo()
    {
        // R8.15: a restart finds a run still marked as running. What its log holds is kept, and the run says it was cut.
        var (workspaceId, userId) = await IdsAsync("ada@neurail.test");
        var id = Guid.NewGuid();
        RunEvent[] before = [new RunStarted(id.ToString("N"), "main"), new WidgetStarted("name")];
        await _factory.ChangeInWorkspaceAsync(workspaceId, db =>
        {
            db.Runs.Add(new RunRecord
            {
                Id = id,
                ProjectId = _projectId,
                WorkflowId = "main",
                Status = RunRecordStatus.Running,
                StartedAt = DateTime.UtcNow.AddMinutes(-5),
                StartedBy = userId,
                Trigger = RunTriggers.Editor,
                Labels = "{}",
                Events = "[]",
            });
            db.RunLogChunks.Add(new RunLogChunk { Id = Guid.NewGuid(), RunId = id, First = 1, Count = 2, Events = JsonSerializer.Serialize(before, JsonSerializerOptions.Web) });
            return Task.CompletedTask;
        });

        var marked = await _factory.Services.GetServices<IHostedService>().OfType<RunRecovery>().Single().RecoverAsync(Ct);

        RunRecord? record = null;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => record = await db.Runs.AsNoTracking().SingleAsync(run => run.Id == id, Ct));
        var (chunks, count) = await LogAsync(workspaceId, id);
        var listed = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
        var replay = await ReadAsync(_client, $"api/v1/runs/{id}/events");

        // A reader that had more of the run in memory than its log kept still hears how it ended, one position on.
        var past = await ReadAsync(_client, $"api/v1/runs/{id}/events?after=7");
        Assert.Equal(8, Assert.Single(past).Position);
        Assert.Equal(RunIssues.InterruptedCode, Assert.Single(Assert.IsType<RunCompleted>(past[0].Event).Issues).Code);
        Assert.Equal(1, marked);
        Assert.Equal(RunRecordStatus.Interrupted, record!.Status);
        Assert.Empty(chunks);
        Assert.Equal(3, count);
        Assert.Equal((RunStage.Interrupted, "The server stopped or restarted while this ran, so it didn't finish."), (listed.Stage, listed.Message));
        Assert.Equal([typeof(RunStarted), typeof(WidgetStarted), typeof(RunCompleted)], replay.Select(entry => entry.Event.GetType()));
        Assert.Equal(RunIssues.InterruptedCode, Assert.Single(((RunCompleted)replay[^1].Event).Issues).Code);
        var finished = Assert.Single(await AuditAsync(AuditEventTypes.RunFinished));
        Assert.Equal("Interrupted", JsonDocument.Parse(finished.Details!).RootElement.GetProperty("status").GetString());
    }

    private string RunPath() => $"api/v1/projects/{_projectId}/workflows/main/runs";

    private Task<LiveRun> StartAsync(RunRequestDto input) => LiveRun.StartAsync(_client, RunPath(), input, Ct);

    private async Task<(List<RunLogChunk> Chunks, int Count)> LogAsync(Guid workspaceId, Guid runId)
    {
        List<RunLogChunk> chunks = [];
        var count = 0;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db =>
        {
            chunks = await db.RunLogChunks.AsNoTracking().Where(chunk => chunk.RunId == runId).OrderBy(chunk => chunk.First).ToListAsync(Ct);
            count = await db.Runs.Where(run => run.Id == runId).Select(run => run.EventCount).SingleAsync(Ct);
        });
        return (chunks, count);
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

    private static async Task<List<(int Position, RunEvent Event)>> ReadAsync(HttpClient client, string path, RunRequestDto? start = null)
    {
        using var request = new HttpRequestMessage(start is null ? HttpMethod.Get : HttpMethod.Post, path) { Content = start is null ? null : JsonContent.Create(start) };
        return await ReadAsync(await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct));
    }

    // Reads a run stream to its end with each event's id, which is its position.
    private static async Task<List<(int Position, RunEvent Event)>> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Ct));
        var entries = new List<(int, RunEvent)>();
        var (id, data) = (0, new System.Text.StringBuilder());
        while (await reader.ReadLineAsync(Ct) is { } line)
        {
            if (line.StartsWith("id:", StringComparison.Ordinal))
            {
                id = int.Parse(line.AsSpan(3).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                data.Append(line.AsSpan(5).Trim());
            }
            else if (line.Length == 0 && data.Length > 0)
            {
                entries.Add((id, JsonSerializer.Deserialize<RunEvent>(data.ToString(), JsonSerializerOptions.Web)!));
                data.Clear();
            }
        }

        return entries;
    }

    /// <summary>A database that refuses the first writes of a run's log, then takes them.</summary>
    private sealed class FailsAtFirst(int times) : SaveChangesInterceptor
    {
        private int _failed;

        public int Failed => Math.Min(times, Volatile.Read(ref _failed));

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<RunLogChunk>().Any() && Interlocked.Increment(ref _failed) <= times
                ? throw new DbUpdateException("The database is busy.")
                : ValueTask.FromResult(result);
    }

    /// <summary>A database that refuses the first writes of a run's end, then takes them.</summary>
    private sealed class FailsTheRunsEnd(int times) : DbCommandInterceptor
    {
        private int _failed;

        public int Failed => Math.Min(times, Volatile.Read(ref _failed));

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            command.CommandText.Contains("UPDATE \"Runs\"", StringComparison.Ordinal) && command.CommandText.Contains("\"Labels\" =", StringComparison.Ordinal)
                && Interlocked.Increment(ref _failed) <= times
                ? throw new DbUpdateException("The database is busy.")
                : ValueTask.FromResult(result);
    }

    /// <summary>A database that refuses every write of a run's log.</summary>
    private sealed class NoRunLog : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<RunLogChunk>().Any()
                ? throw new DbUpdateException("The run log can't be written.")
                : ValueTask.FromResult(result);
    }
}
