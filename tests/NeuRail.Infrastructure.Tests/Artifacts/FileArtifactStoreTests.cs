using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tests.Artifacts;

/// <summary>
/// The file artifact store (DEC-092, spec §2–§6): readable layout, content-addressed files, one catalog row per artifact,
/// a rebuildable catalog, and nothing outside the caller's workspace.
/// </summary>
public sealed class FileArtifactStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Put_Artifact_WritesItUnderTheReadableLayoutWithItsMarkers()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        var kept = await bed.KeepAsync("""{"rows":[]}""");

        var root = bed.Store.WorkspaceFolder(bed.Host.WorkspaceId);
        var file = Assert.Single(Directory.EnumerateFiles(root, "*--facts--*.json", SearchOption.AllDirectories));
        Assert.Equal($"acme--facts--{kept.Hash[..8]}.json", Path.GetFileName(file));
        Assert.Equal($"quarterly-reports/extract-extract/facts/acme@{kept.Hash[..8]}", kept.Name);
        var relative = Path.GetRelativePath(root, file).Replace('\\', '/').Split('/');
        Assert.Equal(["projects", "main", "inferences"], [relative[0], relative[2], relative[4]]);
        Assert.StartsWith("quarterly-reports--p", relative[1], StringComparison.Ordinal);
        Assert.StartsWith("extract-extract--n", relative[3], StringComparison.Ordinal);
        var node = Path.GetDirectoryName(Path.GetDirectoryName(file))!;
        Assert.True(File.Exists(Path.Join(Path.GetDirectoryName(Path.GetDirectoryName(node)), "_project.json")));
        Assert.True(File.Exists(Path.Join(node, "_widget.json")));
        using var index = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Join(node, "_index.json"), Ct));
        Assert.Contains(kept.Id, index.RootElement.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Put_SameContentAndKeyTwice_KeepsOneFileAndOneRow()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        var first = await bed.KeepAsync("{}", key: "k");
        var second = await bed.KeepAsync("{}", key: "k");

        Assert.Equal(first.Id, second.Id);
        Assert.Single(Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), "*.json", SearchOption.AllDirectories), path => path.Contains("--facts--", StringComparison.Ordinal));
        await using var scope = bed.Host.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Artifacts.CountAsync(Ct));
    }

    [Fact]
    public async Task Put_SameContentUnderAHigherLabel_RaisesTheLabelAndNeverLowersIt()
    {
        // Security review, Iteration 3 close: a store made Confidential later must not leave its earlier files Internal.
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}", key: "k", sensitivity: NeuRail.Core.Data.Sensitivity.Internal);

        await bed.KeepAsync("{}", key: "k", sensitivity: NeuRail.Core.Data.Sensitivity.Confidential);
        await bed.KeepAsync("{}", key: "k", sensitivity: NeuRail.Core.Data.Sensitivity.Public);

        await using var scope = bed.Host.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Artifacts.SingleAsync(Ct);
        Assert.Equal(NeuRail.Core.Data.Sensitivity.Confidential, row.Sensitivity);
    }

    [Fact]
    public async Task Find_ByOperationKey_FindsItAndReadsItBack()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("""{"a":1}""", key: "k");

        var found = await bed.Store.FindAsync(bed.At(), ArtifactHash.OfText("k"), Ct);

        Assert.Equal(kept.Id, found?.Id);
        await using var content = await bed.Store.OpenReadAsync(bed.At(), found!, Ct);
        Assert.Equal("""{"a":1}""", await new StreamReader(content).ReadToEndAsync(Ct));
        Assert.Null(await bed.Store.FindAsync(bed.At("other"), ArtifactHash.OfText("k"), Ct));
    }

    [Fact]
    public async Task OpenRead_AnotherNodeOfTheWorkflow_ReadsItButNotFromAnotherProject()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{\"deck\":1}", ArtifactFolder.Packages, nodeId: "presentation");

        await using (var content = await bed.Store.OpenReadAsync(bed.At("doodle"), kept, Ct))
        {
            using var reader = new StreamReader(content);
            Assert.Equal("{\"deck\":1}", await reader.ReadToEndAsync(Ct));
        }

        await Assert.ThrowsAsync<FileNotFoundException>(() => bed.Store.OpenReadAsync(bed.At("doodle", projectId: Guid.NewGuid()), kept, Ct));
        await Assert.ThrowsAsync<FileNotFoundException>(() => bed.Store.OpenReadAsync(bed.At("doodle") with { WorkflowId = "other" }, kept, Ct));
        await Assert.ThrowsAsync<FileNotFoundException>(() => bed.Store.OpenReadAsync(bed.At("doodle", workspaceId: Guid.NewGuid()), kept, Ct));
        Assert.Empty(await bed.Store.ListAsync(bed.At("doodle"), new ArtifactQuery(), Ct));
    }

    [Fact]
    public async Task Find_FromAnotherWorkspace_FindsNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}", key: "k");
        var other = await OtherWorkspaceAsync(bed);

        Assert.Null(await bed.Store.FindAsync(bed.At(workspaceId: other), ArtifactHash.OfText("k"), Ct));
        Assert.Null(await bed.Store.PutAsync(bed.At(workspaceId: other), ArtifactDraft.Text(ArtifactFolder.Renders, "x", "preview", "y"), null, Ct));
        Assert.Empty(await bed.Store.ListAsync(bed.At(workspaceId: other), new ArtifactQuery(), Ct));
        await Assert.ThrowsAsync<FileNotFoundException>(() => bed.Store.OpenReadAsync(bed.At(workspaceId: other), kept, Ct));
    }

    [Fact]
    public async Task Put_TextThatLooksSecret_IsNotKept()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        var kept = await bed.Store.PutAsync(bed.At(), ArtifactDraft.Text(ArtifactFolder.Sources, "notes", "parsed", "key sk-proj-abcdefghijklmnopqrstuvwxyz0123456789"), null, Ct);

        Assert.Null(kept);
        Assert.False(Directory.Exists(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId)) && Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), "*--parsed--*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task Put_OverTheSizeCap_IsNotKept()
    {
        await using var bed = await ArtifactTestBed.StartAsync(options => options.MaxArtifactMegabytes = 1);

        var kept = await bed.Store.PutAsync(bed.At(), new ArtifactDraft(ArtifactFolder.Renders, "big", "preview", "image/png", new byte[(1024 * 1024) + 1]), null, Ct);

        Assert.Null(kept);
    }

    [Fact]
    public async Task Put_KeyThatIsNotAHash_Throws()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => bed.Store.PutAsync(bed.At(), ArtifactDraft.Text(ArtifactFolder.Renders, "x", "preview", "y"), "../../escape", Ct));
    }

    [Fact]
    public async Task Put_UnknownProject_IsNotKept()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        Assert.Null(await bed.Store.PutAsync(bed.At(projectId: Guid.NewGuid()), ArtifactDraft.Text(ArtifactFolder.Renders, "x", "preview", "y"), null, Ct));
    }

    [Fact]
    public async Task List_ByKind_ListsTheNodesArtifacts()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}", kind: "facts");
        await bed.KeepAsync("[]", ArtifactFolder.Renders, kind: "preview");

        var listed = await bed.Store.ListAsync(bed.At(), new ArtifactQuery { Kind = "preview" }, Ct);

        Assert.Equal("preview", Assert.Single(listed).Kind);
    }

    [Fact]
    public async Task RebuildCatalog_RowsLost_BringsThemBackFromTheIndex()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}", key: "k");
        await using (var scope = bed.Host.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Artifacts.ExecuteDeleteAsync(Ct);
        }

        var added = await bed.Store.RebuildCatalogAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(1, added);
        Assert.Equal(kept.Id, (await bed.Store.FindAsync(bed.At(), ArtifactHash.OfText("k"), Ct))?.Id);
    }

    [Theory]
    [InlineData("path", "../../../escape.json")]
    [InlineData("path", "projects\\x.json")]
    [InlineData("path", "")]
    [InlineData("id", "not-a-guid")]
    [InlineData("folder", "elsewhere")]
    [InlineData("kind", "Facts")]
    [InlineData("subject", "../acme")]
    [InlineData("qualifier", "en_CA")]
    [InlineData("hash", "abc")]
    [InlineData("opKey", "../../k")]
    [InlineData("mediaType", "")]
    public async Task RebuildCatalog_EditedIndexEntry_IsSkipped(string field, string value)
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}", key: "k");
        await EditIndexAsync(bed, index => index["artifacts"]![0]![field] = value);

        Assert.Equal(0, await bed.Store.RebuildCatalogAsync(bed.Host.WorkspaceId, Ct));
    }

    [Theory]
    [InlineData("projectId", "not-a-guid")]
    [InlineData("workflowId", "")]
    [InlineData("nodeId", "")]
    [InlineData("artifacts", "none")]
    public async Task RebuildCatalog_EditedIndexHeader_IsSkipped(string field, string value)
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}", key: "k");
        await EditIndexAsync(bed, index => index[field] = value);

        Assert.Equal(0, await bed.Store.RebuildCatalogAsync(bed.Host.WorkspaceId, Ct));
    }

    [Fact]
    public async Task RebuildCatalog_BrokenIndexOrMissingFile_AddsNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}", key: "k");
        var otherNode = await bed.KeepAsync("[]", nodeId: "chart");
        var indexes = await ClearRowsAsync(bed);
        await File.WriteAllTextAsync(indexes.Single(path => path.Contains("extract-extract", StringComparison.Ordinal)), "{ not json", Ct);
        File.Delete(Assert.Single(Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), $"*{otherNode.Hash[..8]}.json", SearchOption.AllDirectories)));

        Assert.Equal(0, await bed.Store.RebuildCatalogAsync(bed.Host.WorkspaceId, Ct));
        Assert.Null(await bed.Store.FindAsync(bed.At(), ArtifactHash.OfText("k"), Ct));
        Assert.NotNull(kept);
    }

    [Fact]
    public async Task RebuildCatalog_NothingKept_AddsNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        Assert.Equal(0, await bed.Store.RebuildCatalogAsync(bed.Host.WorkspaceId, Ct));
        Assert.Equal(0, bed.Store.DeleteProjectFolders(bed.Host.WorkspaceId, bed.ProjectId));
    }

    [Fact]
    public async Task Find_FileDeletedByHand_FindsNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}", key: "k");
        File.Delete(Assert.Single(Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), $"*{kept.Hash[..8]}.json", SearchOption.AllDirectories)));

        Assert.Null(await bed.Store.FindAsync(bed.At(), ArtifactHash.OfText("k"), Ct));
        await Assert.ThrowsAsync<FileNotFoundException>(() => bed.Store.OpenReadAsync(bed.At(), kept, Ct));
    }

    [Fact]
    public async Task Put_SameFileAfterItWasCleared_KeepsItAgain()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("[]", ArtifactFolder.Renders, key: "k", kind: "preview");
        await bed.Maintenance.ClearAsync(bed.Host.WorkspaceId, bed.ProjectId, rendersOnly: true, Ct);

        var again = await bed.KeepAsync("[]", ArtifactFolder.Renders, key: "k", kind: "preview");

        Assert.Equal(kept.Id, again.Id);
        Assert.Equal(again.Id, (await bed.Store.FindAsync(bed.At(), ArtifactHash.OfText("k"), Ct))?.Id);
    }

    [Fact]
    public async Task RecordUses_UnknownArtifactOrNone_RecordsNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        await bed.Store.RecordUsesAsync(bed.Host.WorkspaceId, [], Ct);
        await bed.Store.RecordUsesAsync(bed.Host.WorkspaceId, [new ArtifactUseEntry("run", "step", Guid.NewGuid(), "read", bed.Host.Time.GetUtcNow())], Ct);

        await using var scope = bed.Host.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().ArtifactUses.CountAsync(Ct));
    }

    [Fact]
    public async Task DeleteProjectFolders_RemovesOnlyThatProjectsFolders()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}");
        var otherProject = await ArtifactTestBed.AddProjectAsync(bed.Host, "Quarterly Reports");
        await bed.Store.PutAsync(bed.At(projectId: otherProject), ArtifactDraft.Text(ArtifactFolder.Renders, "x", "preview", "y"), null, Ct);

        var deleted = bed.Store.DeleteProjectFolders(bed.Host.WorkspaceId, bed.ProjectId);

        Assert.Equal(1, deleted);
        Assert.Single(Directory.EnumerateDirectories(Path.Join(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), "projects")));
    }

    [Fact]
    public async Task WorkspaceFolder_IsUnderTheDataFolderPerWorkspace()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var id = Guid.NewGuid();

        Assert.EndsWith(Path.Join("artifacts", "ws-" + id.ToString("N")), bed.Store.WorkspaceFolder(id), StringComparison.Ordinal);
    }

    private static async Task<List<string>> ClearRowsAsync(ArtifactTestBed bed)
    {
        await using (var scope = bed.Host.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Artifacts.ExecuteDeleteAsync(Ct);
        }

        return [.. Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), "_index.json", SearchOption.AllDirectories)];
    }

    private static async Task EditIndexAsync(ArtifactTestBed bed, Action<JsonNode> edit)
    {
        var path = Assert.Single(await ClearRowsAsync(bed));
        var index = JsonNode.Parse(await File.ReadAllTextAsync(path, Ct))!;
        edit(index);
        await File.WriteAllTextAsync(path, index.ToJsonString(), Ct);
    }

    private static async Task<Guid> OtherWorkspaceAsync(ArtifactTestBed bed)
    {
        var other = Guid.NewGuid();
        await using var scope = bed.Host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Workspaces.Add(new Workspace { Id = other, Name = "Other", CreatedAt = DateTime.UnixEpoch });
        await db.SaveChangesAsync(Ct);
        return other;
    }
}
