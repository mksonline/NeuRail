using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Workspaces;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Who did it (R4.9 to R4.11): projects, workflows and runs keep the acting user's id, lifecycle events are audited with
/// ids, hashes and statuses only (Q8), and the lists show a name only to the user's own workspace.
/// </summary>
public sealed partial class ActorApiTests : IAsyncLifetime
{
    private const string Email = "ada@neurail.test";
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024, MaxRunsPerWorkspace = 2 };
    private HttpClient _client = null!;
    private Guid _projectId;
    private string _userId = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync(Email, "ada");
        _projectId = await NeuRailAppFactory.CreateSampleProjectAsync(_client, "Hello World");
        await using var scope = _factory.Services.CreateAsyncScope();
        _userId = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Users.Where(user => user.Email == Email).Select(user => user.Id).SingleAsync(Ct);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task CreateProject_StampsTheUserAndAuditsItWithTheIdOnly()
    {
        var project = await ProjectRowAsync(_projectId);

        Assert.Equal((_userId, _userId), (project.CreatedBy, project.UpdatedBy));
        var row = Assert.Single(await AuditAsync(AuditEventTypes.ProjectCreated));
        Assert.Equal((_userId, _projectId.ToString(), project.WorkspaceId), (row.UserId, row.Subject, row.WorkspaceId));
        Assert.Equal("new", Details(row).GetProperty("via").GetString());
        AssertNoNames(row);
    }

    [Fact]
    public async Task UpdateAndConfigureProject_StampTheUserAndAuditEachChange()
    {
        Assert.True((await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}", new { name = "Renamed", description = "Secret plans" }, Ct)).IsSuccessStatusCode);

        Assert.Equal(_userId, (await ProjectRowAsync(_projectId)).UpdatedBy);
        // The project got the sample's agents when it was made, which is a change of its configuration.
        var rows = await AuditAsync(AuditEventTypes.ProjectUpdated);
        Assert.Equal(["configuration", "details"], rows.Select(each => Details(each).GetProperty("change").GetString()));
        var row = rows[^1];
        Assert.Equal((_userId, _projectId.ToString()), (row.UserId, row.Subject));
        AssertNoNames(row, "Renamed", "Secret plans");
    }

    [Fact]
    public async Task SaveWorkflow_StampsTheUserAndAuditsTheVersionAndHash()
    {
        var response = await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main", new WorkflowSaveDto(1, HelloWorld), Ct);
        Assert.True(response.IsSuccessStatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var workflow = await db.Workflows.IgnoreQueryFilters().SingleAsync(row => row.ProjectId == _projectId, Ct);
        Assert.Equal(_userId, workflow.UpdatedBy);
        Assert.Equal(_userId, (await ProjectRowAsync(_projectId)).UpdatedBy);
        var row = Assert.Single(await AuditAsync(AuditEventTypes.WorkflowSaved));
        Assert.Equal((_userId, $"{_projectId}/main"), (row.UserId, row.Subject));
        Assert.Equal(workflow.Version, Details(row).GetProperty("version").GetInt32());
        Assert.Equal(WorkflowHash.Of(workflow.Document), Details(row).GetProperty("hash").GetString());
        AssertNoNames(row, "My first", "Hello");
    }

    [Fact]
    public async Task SaveWorkflow_Refused_AuditsNothing()
    {
        var stale = await _client.PutAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main", new WorkflowSaveDto(7, HelloWorld), Ct);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Empty(await AuditAsync(AuditEventTypes.WorkflowSaved));
    }

    [Fact]
    public async Task ImportAndDuplicate_StampTheUserAndSayHowTheProjectCameToBe()
    {
        var imported = await _client.PostAsJsonAsync("api/v1/projects/import", new ImportDto(Fixtures.Read(Fixtures.HelloWorld), true), Ct);
        var importedId = (await imported.Content.ReadFromJsonAsync<ImportResultDto>(JsonSerializerOptions.Web, Ct))!.Project!.Id;
        var copy = (await (await _client.PostAsync($"api/v1/projects/{importedId}/duplicate", null, Ct)).Content.ReadFromJsonAsync<ProjectDto>(Ct))!;

        Assert.Equal(_userId, (await ProjectRowAsync(importedId)).CreatedBy);
        Assert.Equal(_userId, (await ProjectRowAsync(copy.Id)).CreatedBy);
        var created = await AuditAsync(AuditEventTypes.ProjectCreated);
        Assert.Equal(
            [(_projectId.ToString(), "new"), (importedId.ToString(), "import"), (copy.Id.ToString(), "duplicate")],
            created.Select(row => (row.Subject!, Details(row).GetProperty("via").GetString()!)));
    }

    [Fact]
    public async Task Run_KeepsWhoStartedItAndTheHashAndAuditsItsStartAndEnd()
    {
        await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct);

        await RunAsync();

        var run = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
        var hash = WorkflowHash.Of(HelloWorld);
        Assert.Equal(("ada", (bool?)true, hash, RunTriggers.Editor), (run.StartedBy, run.StartedByAdministrator, run.WorkflowHash, run.Trigger));
        Assert.Equal(64, hash.Length);
        var started = Assert.Single(await AuditAsync(AuditEventTypes.RunStarted));
        var finished = Assert.Single(await AuditAsync(AuditEventTypes.RunFinished));
        Assert.Equal((_userId, $"{_projectId}/main"), (started.UserId, started.Subject));
        Assert.Equal((_userId, $"{_projectId}/main"), (finished.UserId, finished.Subject));
        Assert.Equal((run.Id.ToString(), hash, RunTriggers.Editor, true, false), (
            Details(started).GetProperty("run").GetString(),
            Details(started).GetProperty("hash").GetString(),
            Details(started).GetProperty("trigger").GetString(),
            Details(started).GetProperty("administrator").GetBoolean(),
            Details(started).GetProperty("target").GetBoolean()));
        Assert.Equal((run.Id.ToString(), hash, "Succeeded", 4, 0), (
            Details(finished).GetProperty("run").GetString(),
            Details(finished).GetProperty("hash").GetString(),
            Details(finished).GetProperty("status").GetString(),
            Details(finished).GetProperty("steps").GetInt32(),
            Details(finished).GetProperty("failed").GetInt32()));
        Assert.True(started.OccurredAt <= finished.OccurredAt);
        AssertNoNames(started, "Hello", "ECHO");
        AssertNoNames(finished, "Hello", "ECHO");
    }

    [Fact]
    public async Task Run_PrunedByTheCap_KeepsItsAuditRows()
    {
        // The audit log outlives run history: the cap deletes old runs, never who ran what.
        await AssistantSeeds.EchoAsync(_client, "Local Ollama", Ct);

        for (var run = 0; run < 3; run++)
        {
            await RunAsync();
        }

        Assert.Equal(2, (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items.Count);
        Assert.Equal(3, (await AuditAsync(AuditEventTypes.RunStarted)).Count);
        Assert.Equal(3, (await AuditAsync(AuditEventTypes.RunFinished)).Count);
    }

    [Fact]
    public async Task Run_Refused_IsAuditedAsFailed()
    {
        // No credential: the run is refused before it starts, and the refusal is still on record.
        await RunAsync();

        var finished = Assert.Single(await AuditAsync(AuditEventTypes.RunFinished));
        Assert.Equal("Failed", Details(finished).GetProperty("status").GetString());
        Assert.Single(await AuditAsync(AuditEventTypes.RunStarted));
    }

    [Fact]
    public async Task Projects_List_NamesWhoUpdatedEach()
    {
        var projects = await _client.GetFromJsonAsync<JsonElement>("api/v1/projects", Ct);

        Assert.Contains("\"updatedBy\":\"ada\"", projects.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(_userId, projects.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("ada", (await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{_projectId}", Ct))!.UpdatedBy);
    }

    [Fact]
    public async Task Names_OfAUserOutsideTheWorkspace_StayUnknown()
    {
        // A row that carries another workspace's user id (it can't happen through the API) must not reveal that user's name.
        var other = await _factory.AddUserAsync("eve@neurail.test", "correct horse battery", "eve");
        var workspaceId = (await ProjectRowAsync(_projectId)).WorkspaceId;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => (await db.Projects.SingleAsync(row => row.Id == _projectId, Ct)).UpdatedBy = other.Id);

        var project = await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{_projectId}", Ct);

        Assert.Null(project!.UpdatedBy);
    }

    [Fact]
    public async Task EarlierRows_WithoutAnActor_AreServedAsUnknown()
    {
        var workspaceId = (await ProjectRowAsync(_projectId)).WorkspaceId;
        await _factory.ChangeInWorkspaceAsync(workspaceId, async db => (await db.Projects.SingleAsync(row => row.Id == _projectId, Ct)).UpdatedBy = null);

        Assert.Null((await _client.GetFromJsonAsync<ProjectDto>($"api/v1/projects/{_projectId}", Ct))!.UpdatedBy);
    }

    [Fact]
    public async Task AuditEvents_AreReadOnlyInsideTheirWorkspace()
    {
        // The audit table has the workspace filter of every other table: a query in another workspace finds nothing.
        var other = await _factory.AddUserAsync("eve@neurail.test", "correct horse battery", "eve");
        var mine = (await ProjectRowAsync(_projectId)).WorkspaceId;
        await using var scope = _factory.Services.CreateAsyncScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<NeuRailDbContext>>();
        await using var theirs = new NeuRailDbContext(options, new FixedWorkspaceContext(other.WorkspaceId));
        await using var own = new NeuRailDbContext(options, new FixedWorkspaceContext(mine));

        Assert.Empty(await theirs.AuditEvents.Where(row => row.Type == AuditEventTypes.ProjectCreated).ToListAsync(Ct));
        Assert.Single(await own.AuditEvents.Where(row => row.Type == AuditEventTypes.ProjectCreated).ToListAsync(Ct));
    }

    [Fact]
    public async Task Accept_StartCanNotBeRecorded_StoresNothingAndTheRunsPlaceIsFreed()
    {
        // Security review, M15, as it holds since a run is a saved request (R8.8): a run whose request and start
        // can't be recorded never starts, and the place it held among the user's runs that may wait is freed, so a
        // closed tab can't use them up. Before, RunHistory took the run's events and a callback that freed the place;
        // since M29 the endpoint holds the place in the run's job and lets the job go when the request can't be
        // saved; since M31 the place is the job's own in the queue (no separate registry to ask).
        var workspaceId = (await ProjectRowAsync(_projectId)).WorkspaceId;
        var queue = _factory.Services.GetRequiredService<RunQueue>();
        var job = new RunJob(
            Guid.NewGuid(), workspaceId, _projectId, new RunActor(_userId, true, RunTriggers.Editor), HelloWorld, null, RunRequest.Of(new RunRequestDto(HelloWorld)))
        {
            MayWait = true,
            StartedAt = DateTime.UtcNow,
        };
        Assert.Null(queue.TryHold(job));
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var history = scope.ServiceProvider.GetRequiredService<RunHistory>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => history.AcceptAsync(job, gone.Token));
        }

        queue.Release(job);

        Assert.Empty(await AuditAsync(AuditEventTypes.RunStarted));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Runs.IgnoreQueryFilters().ToListAsync(Ct));
        }

        Assert.Equal(0, queue.Count);
        Assert.Empty(job.Feed.Snapshot());

        // Nothing of the run is left in the queue: the next run that may wait for the user starts at once.
        Assert.Empty(queue.Live());
        Assert.Empty(queue.States(workspaceId));
        Assert.Null(queue.Find(workspaceId, _userId, job.RunId));
    }

    [Fact]
    public void WorkflowHash_IsStableAndChangesWithTheWorkflow()
    {
        var same = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

        Assert.Equal(WorkflowHash.Of(HelloWorld), WorkflowHash.Of(same));
        Assert.NotEqual(WorkflowHash.Of(HelloWorld), WorkflowHash.Of(HelloWorld with { Name = "Other" }));
        Assert.Matches("^[0-9a-f]{64}$", WorkflowHash.Of(HelloWorld));
    }

    private static JsonElement Details(AuditEvent row) => JsonDocument.Parse(row.Details!).RootElement;

    private void AssertNoNames(AuditEvent row, params string[] content)
    {
        // Ids and hashes are random hex, which now and then spells "ada" (seen in a project id), so they are taken out first:
        // what is left is everything a name, an address or content could hide in.
        var text = IdOrHash().Replace($"{row.Subject} {row.Details}", "#");
        Assert.All((string[])["ada", Email, "Hello World", .. content], word => Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}|[0-9a-f]{64}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IdOrHash();

    private async Task RunAsync()
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/workflows/main/runs", new RunRequestDto(HelloWorld), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await response.Content.ReadAsStringAsync(Ct);
    }

    private async Task<Project> ProjectRowAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == id, Ct);
    }

    private async Task<List<AuditEvent>> AuditAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.Type == type).OrderBy(row => row.OccurredAt).ThenBy(row => row.Id).ToListAsync(Ct);
    }
}
