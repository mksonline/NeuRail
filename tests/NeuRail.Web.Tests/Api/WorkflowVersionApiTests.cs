using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Api;

/// <summary>
/// Workflow versions (R8.4 to R8.7, demo step 2): a save that changes the content makes a version, history lists
/// them, restore saves an old one as a new version, and a run names the version it used.
/// </summary>
public sealed class WorkflowVersionApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new() { ImportBytes = 64 * 1024 };
    private HttpClient _client = null!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WorkflowDocument First => WorkflowApiTests.NamedInputs();

    private static WorkflowDocument Second => First with { Widgets = [.. First.Widgets.Select(node => node.Id == "tone" ? Text("tone", "formal") : node)] };

    private static WorkflowDocument HelloWorld { get; } = ProjectSerializer.Read(Fixtures.Read(Fixtures.HelloWorld)).Project!.Workflows[0];

    private string Path => $"api/v1/projects/{_projectId}/workflows/main";

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateSampleProjectAsync(_client, "Versions");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Save_ThatChangesTheContent_MakesAVersion_AndOneThatDoesntMakesNone()
    {
        var stored = await SaveAsync(1, First);
        stored = await SaveAsync(stored, First);
        stored = await SaveAsync(stored, First with { Viewport = new Viewport(300, 400, 0.5) });
        stored = await SaveAsync(stored, First with { Widgets = [.. First.Widgets.Select(widget => widget with { Collapsed = true })] });
        Assert.All((await _client.GetFromJsonAsync<WorkflowDto>(Path, Ct))!.Document.Widgets, widget => Assert.True(widget.Collapsed));

        var afterOne = await HistoryAsync();
        await SaveAsync(stored, Second);
        var afterTwo = await HistoryAsync();

        // The new project's empty workflow isn't a version; saving the same content, only another view or collapsed cards (R9.16), makes none.
        var only = Assert.Single(afterOne.Versions);
        Assert.Equal((1, "ada@neurail.test", true, (int?)null), (only.Number, only.CreatedBy, only.Current, only.RestoredFrom));
        Assert.Equal(DateTimeKind.Utc, only.CreatedAt.Kind);
        Assert.Equal([2, 1], afterTwo.Versions.Select(version => version.Number));
        Assert.Equal([true, false], afterTwo.Versions.Select(version => version.Current));
        Assert.Equal(2, afterTwo.Total);
    }

    [Fact]
    public async Task Save_OfAWorkflowFromBeforeVersions_KeepsWhatWasStoredAsVersion1()
    {
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(First));

        await SaveAsync(1, Second);

        var history = await HistoryAsync();
        Assert.Equal([2, 1], history.Versions.Select(version => version.Number));
        var first = await _client.GetFromJsonAsync<WorkflowVersionDetailDto>($"{Path}/versions/1", Ct);
        Assert.Equal(WorkflowSerializer.Write(First), WorkflowSerializer.Write(first!.Document));
    }

    [Fact]
    public async Task Get_AVersion_IsItsWorkflowAsItWasSaved()
    {
        var stored = await SaveAsync(1, First);
        await SaveAsync(stored, Second);

        var first = await _client.GetFromJsonAsync<WorkflowVersionDetailDto>($"{Path}/versions/1", Ct);
        var second = await _client.GetFromJsonAsync<WorkflowVersionDetailDto>($"{Path}/versions/2", Ct);

        Assert.Equal(WorkflowSerializer.Write(First), WorkflowSerializer.Write(first!.Document));
        Assert.Equal(WorkflowSerializer.Write(Second), WorkflowSerializer.Write(second!.Document));
        Assert.Equal((1, false, 2, true), (first.Version.Number, first.Version.Current, second.Version.Number, second.Version.Current));
    }

    [Fact]
    public async Task Restore_TheFirstVersion_SavesItsContentAsANewVersion()
    {
        var stored = await SaveAsync(1, First);
        stored = await SaveAsync(stored, Second);

        var response = await _client.PostAsJsonAsync($"{Path}/versions/1/restore", new WorkflowRestoreDto(stored), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<WorkflowSavedDto>(Ct))!;
        Assert.Equal(stored + 1, saved.Version);
        var loaded = (await _client.GetFromJsonAsync<WorkflowDto>(Path, Ct))!;
        Assert.Equal((saved.Version, WorkflowSerializer.Write(First)), (loaded.Version, WorkflowSerializer.Write(loaded.Document)));
        var history = await HistoryAsync();
        Assert.Equal([3, 2, 1], history.Versions.Select(version => version.Number));
        Assert.Equal([(int?)1, null, null], history.Versions.Select(version => version.RestoredFrom));
        Assert.Equal([true, false, false], history.Versions.Select(version => version.Current));
        var audited = await AuditAsync(AuditEventTypes.WorkflowSaved);
        Assert.Contains("\"restoredFrom\":1", audited[^1].Details, StringComparison.Ordinal);
        Assert.Contains("\"number\":3", audited[^1].Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_WhenTheWorkflowChangedSinceThePageLoadedIt_Is409AndChangesNothing()
    {
        var stored = await SaveAsync(1, First);
        var stale = stored;
        await SaveAsync(stored, Second);

        var response = await _client.PostAsJsonAsync($"{Path}/versions/1/restore", new WorkflowRestoreDto(stale), Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(WorkflowSerializer.Write(Second), WorkflowSerializer.Write((await _client.GetFromJsonAsync<WorkflowDto>(Path, Ct))!.Document));
        Assert.Equal(2, (await HistoryAsync()).Total);
    }

    [Fact]
    public async Task Restore_WithoutAntiforgeryToken_Is400AndChangesNothing()
    {
        var stored = await SaveAsync(1, First);
        stored = await SaveAsync(stored, Second);
        _client.DefaultRequestHeaders.Remove(NeuRailAppFactory.AntiforgeryHeader);

        var response = await _client.PostAsJsonAsync($"{Path}/versions/1/restore", new WorkflowRestoreDto(stored), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await HistoryAsync()).Total);
    }

    [Fact]
    public async Task Versions_OfAnotherWorkspace_Are404AndUnchanged()
    {
        var stored = await SaveAsync(1, First);
        stored = await SaveAsync(stored, Second);
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Path}/versions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Path}/versions/1", Ct)).StatusCode);
        var restore = await other.PostAsJsonAsync($"{Path}/versions/1/restore", new WorkflowRestoreDto(stored), Ct);

        Assert.Equal(HttpStatusCode.NotFound, restore.StatusCode);
        Assert.Equal(stored, (await _client.GetFromJsonAsync<WorkflowDto>(Path, Ct))!.Version);
        Assert.Equal(2, (await HistoryAsync()).Total);
    }

    [Fact]
    public async Task Versions_UnknownNumberOrWorkflow_Are404()
    {
        var stored = await SaveAsync(1, First);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"{Path}/versions/7", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsJsonAsync($"{Path}/versions/7/restore", new WorkflowRestoreDto(stored), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/projects/{_projectId}/workflows/other/versions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"api/v1/projects/{_projectId}/workflows/{new string('a', 65)}/versions", Ct)).StatusCode);
    }

    [Fact]
    public async Task Run_OfSavedContent_NamesItsVersion_AndOfUnsavedChanges_ADraftThatASaveNumbers()
    {
        var stored = await SaveAsync(1, HelloWorld);
        var changed = HelloWorld with { Widgets = [.. HelloWorld.Widgets.Select(node => node.Id == "name" ? node with { Label = "Who" } : node)] };

        await RunAsync(HelloWorld);
        await RunAsync(changed);
        var before = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items;
        await SaveAsync(stored, changed);
        var after = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items;

        // Newest first: the run of the unsaved changes, then the run of version 1.
        Assert.Equal([(null, true), (1, false)], before.Select(run => (run.WorkflowVersion, run.UnsavedChanges)));
        Assert.Equal([(2, false), (1, false)], after.Select(run => (run.WorkflowVersion, run.UnsavedChanges)));
        var detail = await _client.GetFromJsonAsync<RunDetailDto>($"api/v1/runs/{after[0].Id}", Ct);
        Assert.Equal(2, detail!.Run.WorkflowVersion);
        Assert.Equal(2, (await HistoryAsync()).Total);
        Assert.Equal(0, await DraftsAsync());
    }

    [Fact]
    public async Task Run_OfAWorkflowThatHasNoVersionYet_MakesWhatIsStoredVersion1()
    {
        await _factory.SetWorkflowDocumentAsync(_projectId, WorkflowSerializer.Write(HelloWorld));

        await RunAsync(HelloWorld);

        var run = Assert.Single((await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items);
        Assert.Equal((1, false), (run.WorkflowVersion, run.UnsavedChanges));
        Assert.Equal(1, Assert.Single((await HistoryAsync()).Versions).Number);
    }

    [Fact]
    public async Task Draft_GoesWithTheLastRunThatNamesIt_AndVersionsStay()
    {
        await SaveAsync(1, HelloWorld);
        var changed = HelloWorld with { Widgets = [.. HelloWorld.Widgets.Select(node => node.Id == "name" ? node with { Label = "Who" } : node)] };
        await RunAsync(changed);
        await RunAsync(changed);
        var runs = (await _client.GetFromJsonAsync<RunPageDto>("api/v1/runs", Ct))!.Items;

        // Two runs of the same unsaved changes share one draft; it stays while either run does.
        Assert.Equal(1, await DraftsAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/runs/{runs[0].Id}", Ct)).StatusCode);
        Assert.Equal(1, await DraftsAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/runs/{runs[1].Id}", Ct)).StatusCode);

        Assert.Equal(0, await DraftsAsync());
        Assert.Equal(1, (await HistoryAsync()).Total);
    }

    private static WidgetNode Text(string id, string text) => new()
    {
        Id = id,
        Type = "flowchemy.start",
        Version = 2,
        Position = new Position(100, 100),
        Properties = new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = "Text", ["value"] = text }) },
    };

    private async Task<int> SaveAsync(int version, WorkflowDocument document)
    {
        var response = await _client.PutAsJsonAsync(Path, new WorkflowSaveDto(version, document), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<WorkflowSavedDto>(Ct))!.Version;
    }

    private async Task<WorkflowHistoryDto> HistoryAsync() => (await _client.GetFromJsonAsync<WorkflowHistoryDto>($"{Path}/versions", Ct))!;

    private async Task RunAsync(WorkflowDocument document)
    {
        var response = await _client.PostAsJsonAsync($"{Path}/runs", new RunRequestDto(document), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Reading the whole stream lets the run end, which is when it is stored.
        await response.Content.ReadAsStringAsync(Ct);
    }

    private async Task<int> DraftsAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().WorkflowVersions.IgnoreQueryFilters().CountAsync(version => version.Number == null, Ct);
    }

    private async Task<List<AuditEvent>> AuditAsync(string type)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == type).OrderBy(row => row.Id).ToListAsync(Ct);
    }
}
