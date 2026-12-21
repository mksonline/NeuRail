using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tests.Artifacts;

/// <summary>A test host with one project and helpers to keep artifacts for its widgets (DEC-092).</summary>
internal sealed class ArtifactTestBed : IAsyncDisposable
{
    private ArtifactTestBed(TestHost host, Guid projectId)
    {
        Host = host;
        ProjectId = projectId;
    }

    public TestHost Host { get; }

    public Guid ProjectId { get; }

    public FileArtifactStore Store => Host.Services.GetRequiredService<FileArtifactStore>();

    public ArtifactMaintenance Maintenance => Host.Services.GetRequiredService<ArtifactMaintenance>();

    /// <summary>Gets the catalog the Artifacts and Decisions views read (DEC-093).</summary>
    public ArtifactCatalog Catalog => Host.Services.GetRequiredService<ArtifactCatalog>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<ArtifactTestBed> StartAsync(Action<ArtifactOptions>? options = null)
    {
        var host = await TestHost.StartAsync(services => services.Configure<ArtifactOptions>(artifact => options?.Invoke(artifact)));
        var projectId = await AddProjectAsync(host, "Quarterly Reports");
        return new ArtifactTestBed(host, projectId);
    }

    public static async Task<Guid> AddProjectAsync(TestHost host, string name)
    {
        await using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var project = new Project { Id = Guid.NewGuid(), Name = name };
        db.Projects.Add(project);
        await db.SaveChangesAsync(Ct);
        return project.Id;
    }

    public ArtifactLocation At(string nodeId = "extract", Guid? workspaceId = null, Guid? projectId = null) =>
        new(workspaceId ?? Host.WorkspaceId, projectId ?? ProjectId, "Quarterly Reports", "main", nodeId, "Extract " + nodeId, "flowchemy.extract", 1, ArtifactHash.OfText(nodeId));

    public async Task<ArtifactRef> KeepAsync(string text, ArtifactFolder folder = ArtifactFolder.Inferences, string nodeId = "extract", string? key = null, string kind = "facts", NeuRail.Core.Data.Sensitivity? sensitivity = null)
    {
        var draft = ArtifactDraft.Text(folder, "acme", kind, text, "application/json");
        var kept = await Store.PutAsync(At(nodeId), sensitivity is { } label ? draft with { Sensitivity = label } : draft, key is null ? null : ArtifactHash.OfText(key), Ct);
        return Assert.IsType<ArtifactRef>(kept);
    }

    public Task UseAsync(ArtifactRef artifact, string runId) =>
        Store.RecordUsesAsync(Host.WorkspaceId, [new ArtifactUseEntry(runId, "extract", Guid.Parse(artifact.Id), "reused", Host.Time.GetUtcNow())], Ct);

    public ValueTask DisposeAsync() => Host.DisposeAsync();
}
