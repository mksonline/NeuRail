using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Data;
using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>Settings → Storage and Clear cache (DEC-092): workspace-scoped, audited, and kept files go to the trash.</summary>
public sealed class ArtifactApiTests : IAsyncLifetime
{
    private readonly NeuRailAppFactory _factory = new();
    private HttpClient _client = default!;
    private Guid _projectId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _client = await _factory.SignedInClientAsync("ada@neurail.test");
        _projectId = await NeuRailAppFactory.CreateProjectAsync(_client, "Reports");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task GetStorage_KeptArtifacts_ListsThemByWidgetAndKind()
    {
        await KeepAsync();

        var storage = (await _client.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!;

        Assert.Equal(2, storage.Items.Count);
        var facts = Assert.Single(storage.Items, item => item.Kind == "facts");
        Assert.Equal((_projectId, "Reports", "extract", "inferences", 1), (facts.ProjectId, facts.ProjectName, facts.WidgetId, facts.Folder, facts.Count));
        Assert.Equal(storage.Items.Sum(item => item.Bytes), storage.KeptBytes);
        Assert.Equal(10L * 1024 * 1024 * 1024, storage.QuotaBytes);
    }

    [Fact]
    public async Task Clear_RendersOnly_TrashesRendersAndIsAudited()
    {
        await KeepAsync();

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/artifacts/clear", new ArtifactClearDto(true), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await response.Content.ReadFromJsonAsync<ArtifactsClearedDto>(Ct))!.Count);
        var storage = (await _client.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!;
        Assert.Equal("facts", Assert.Single(storage.Items).Kind);
        Assert.True(storage.TrashBytes > 0);
        await using var scope = _factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(row => row.Type == AuditEventTypes.ArtifactsCleared).Select(row => row.Subject).ToListAsync(Ct);
        Assert.Contains($"{_projectId:N} renders: 1", Assert.Single(audit), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clear_Everything_LeavesNothingKept()
    {
        await KeepAsync();

        var response = await _client.PostAsJsonAsync($"api/v1/projects/{_projectId}/artifacts/clear", new ArtifactClearDto(false), Ct);

        Assert.Equal(2, (await response.Content.ReadFromJsonAsync<ArtifactsClearedDto>(Ct))!.Count);
        Assert.Empty((await _client.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!.Items);
    }

    [Fact]
    public async Task Clear_UnknownProject_Is404()
    {
        var response = await _client.PostAsJsonAsync($"api/v1/projects/{Guid.NewGuid()}/artifacts/clear", new ArtifactClearDto(false), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Storage_OfAnotherWorkspace_IsNotSeenOrCleared()
    {
        await KeepAsync();
        var other = await _factory.SignedInClientAsync("bob@neurail.test");

        var clear = await other.PostAsJsonAsync($"api/v1/projects/{_projectId}/artifacts/clear", new ArtifactClearDto(false), Ct);
        var theirs = (await other.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!;

        Assert.Equal(HttpStatusCode.NotFound, clear.StatusCode);
        Assert.Empty(theirs.Items);
        Assert.Equal(0, theirs.KeptBytes);
        Assert.Equal(2, (await _client.GetFromJsonAsync<StorageUsageDto>("api/v1/storage", Ct))!.Items.Count);
    }

    [Fact]
    public async Task DeleteProject_RemovesItsArtifactFolders()
    {
        await KeepAsync();
        var store = _factory.Services.GetRequiredService<FileArtifactStore>();
        var folder = Path.Join(store.WorkspaceFolder(await WorkspaceAsync()), "projects");
        Assert.NotEmpty(Directory.EnumerateDirectories(folder));

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"api/v1/projects/{_projectId}", Ct)).StatusCode);

        Assert.Empty(Directory.EnumerateDirectories(folder));
    }

    private async Task<Guid> WorkspaceAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Projects.IgnoreQueryFilters()
            .Where(project => project.Id == _projectId).Select(project => project.WorkspaceId).SingleAsync(Ct);
    }

    private async Task KeepAsync()
    {
        var store = _factory.Services.GetRequiredService<FileArtifactStore>();
        var workspace = await WorkspaceAsync();
        var extract = new ArtifactLocation(workspace, _projectId, "Reports", "main", "extract", "Extract", "flowchemy.extract", 1, ArtifactHash.OfText("extract"));
        var chart = extract with { NodeId = "chart", NodeLabel = "Chart", WidgetType = "flowchemy.chart", DefinitionHash = ArtifactHash.OfText("chart") };
        Assert.NotNull(await store.PutAsync(extract, ArtifactDraft.Text(ArtifactFolder.Inferences, "acme", "facts", "{\"rows\":[]}", "application/json"), ArtifactHash.OfText("facts"), Ct));
        Assert.NotNull(await store.PutAsync(chart, ArtifactDraft.Text(ArtifactFolder.Renders, "summary", "preview", "<svg/>", "image/svg+xml"), ArtifactHash.OfText("chart"), Ct));
    }
}
