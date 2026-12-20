using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;

namespace NeuRail.Infrastructure.Tests.Artifacts;

/// <summary>
/// The catalog behind the Artifacts and Decisions views (DEC-093, spec §9): a project's kept artifacts with the runs that
/// used them, one artifact's versions and uses, its bytes, each widget's latest decisions, Pin and Delete, and nothing
/// of another workspace's.
/// </summary>
public sealed class ArtifactCatalogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_KeptArtifacts_AreListedWithTheRunsThatUsedThem()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var facts = await bed.KeepAsync("""{"a":1}""");
        var drawing = await bed.KeepAsync("<svg/>", ArtifactFolder.Renders, "draw", kind: "preview");
        await bed.Store.RecordUsesAsync(bed.Host.WorkspaceId, [new ArtifactUseEntry("run-1", "extract", Guid.Parse(facts.Id), "produced", bed.Host.Time.GetUtcNow())], Ct);
        bed.Host.Time.Advance(TimeSpan.FromMinutes(1));
        await bed.UseAsync(facts, "run-2");

        var listing = (await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter { WorkflowId = "main" }, Ct))!;

        Assert.Equal(2, listing.Items.Count);
        var item = listing.Items.Single(found => found.Artifact.Id == facts.Id);
        Assert.Equal((2, "run-2", "reused", "extract"), (item.Runs, item.LastRunId, item.LastRole, item.NodeId));
        Assert.Null(listing.Items.Single(found => found.Artifact.Id == drawing.Id).LastRole);
        Assert.Equal(["run-2", "run-1"], listing.Runs.Select(run => run.RunId));
        Assert.Equal((0, 1, 0), (listing.Runs[0].Read, listing.Runs[0].Reused, listing.Runs[0].Produced));
        Assert.Equal(new Dictionary<string, int> { ["extract"] = 1, ["draw"] = 1 }, listing.Counts);
    }

    [Fact]
    public async Task List_Filters_ByWidgetFolderAndRun()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var facts = await bed.KeepAsync("""{"a":1}""");
        await bed.KeepAsync("<svg/>", ArtifactFolder.Renders, "draw", kind: "preview");
        await bed.UseAsync(facts, "run-1");

        var byWidget = await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter { NodeId = "draw" }, Ct);
        var byFolder = await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter { Folder = ArtifactFolder.Inferences }, Ct);
        var byRun = await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter { RunId = "run-1" }, Ct);

        Assert.Equal("draw", Assert.Single(byWidget!.Items).NodeId);
        Assert.Equal(2, byWidget.Counts.Count); // the badges count every widget's
        Assert.Equal(facts.Id, Assert.Single(byFolder!.Items).Artifact.Id);
        var inRun = Assert.Single(byRun!.Items);
        Assert.Equal((facts.Id, "reused"), (inRun.Artifact.Id, inRun.LastRole));
    }

    [Fact]
    public async Task List_ProjectOfAnotherWorkspace_IsNull()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}");

        Assert.Null(await bed.Catalog.ListAsync(Guid.NewGuid(), bed.ProjectId, new ArtifactFilter(), Ct));
        Assert.Null(await bed.Catalog.ListAsync(bed.Host.WorkspaceId, Guid.NewGuid(), new ArtifactFilter(), Ct));
    }

    [Fact]
    public async Task Detail_ListsVersionsAndUses()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var first = await bed.KeepAsync("""{"v":1}""");
        bed.Host.Time.Advance(TimeSpan.FromMinutes(1));
        var second = await bed.KeepAsync("""{"v":2}""");
        await bed.UseAsync(second, "run-9");

        var detail = (await bed.Catalog.DetailAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(second.Id), Ct))!;

        Assert.Equal(second.Id, detail.Item.Artifact.Id);
        Assert.Equal([second.Id, first.Id], detail.Versions.Select(version => version.Artifact.Id));
        var use = Assert.Single(detail.Uses);
        Assert.Equal(("run-9", "reused"), (use.RunId, use.Role));
        Assert.Equal(("run-9", 1), (detail.Item.LastRunId, detail.Item.Runs));
    }

    [Fact]
    public async Task Detail_AnotherWorkspaceOrProject_IsNull()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");
        var other = await ArtifactTestBed.AddProjectAsync(bed.Host, "Other");

        Assert.Null(await bed.Catalog.DetailAsync(Guid.NewGuid(), bed.ProjectId, Guid.Parse(kept.Id), Ct));
        Assert.Null(await bed.Catalog.DetailAsync(bed.Host.WorkspaceId, other, Guid.Parse(kept.Id), Ct));
        Assert.Null(await bed.Catalog.OpenAsync(Guid.NewGuid(), bed.ProjectId, Guid.Parse(kept.Id), Ct));
    }

    [Fact]
    public async Task Open_KeptArtifact_GivesItsBytes()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("""{"a":1}""");

        var (artifact, content) = (await bed.Catalog.OpenAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), Ct))!.Value;
        await using (content)
        {
            using var reader = new StreamReader(content);
            Assert.Equal("""{"a":1}""", await reader.ReadToEndAsync(Ct));
        }

        Assert.Equal(kept.Hash, artifact.Hash);
    }

    [Fact]
    public async Task Decisions_LatestRun_GivesEachWidgetsInferences()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var old = await KeepDecisionsAsync(bed, "acme", "old answer");
        await bed.UseAsync(old, "run-1");
        bed.Host.Time.Advance(TimeSpan.FromMinutes(1));
        var latest = await KeepDecisionsAsync(bed, "acme", "new answer");
        await bed.UseAsync(latest, "run-2");
        await KeepDecisionsAsync(bed, "globex", "never used", "summarize");

        var decisions = (await bed.Catalog.DecisionsAsync(bed.Host.WorkspaceId, bed.ProjectId, "main", Ct))!;

        Assert.Equal(["extract", "summarize"], decisions.Select(node => node.NodeId));
        var extract = decisions[0];
        Assert.Equal("run-2", extract.RunId);
        var (artifact, inferences) = Assert.Single(extract.Artifacts);
        Assert.Equal(latest.Id, artifact.Id);
        Assert.Equal("new answer", Assert.Single(inferences).Answer);
        Assert.Null(decisions[1].RunId);
        Assert.Equal("never used", Assert.Single(Assert.Single(decisions[1].Artifacts).Inferences).Answer);
    }

    [Fact]
    public async Task Decisions_AnotherWorkspace_IsNull()
    {
        await using var bed = await ArtifactTestBed.StartAsync();

        Assert.Null(await bed.Catalog.DecisionsAsync(Guid.NewGuid(), bed.ProjectId, "main", Ct));
        Assert.Empty((await bed.Catalog.DecisionsAsync(bed.Host.WorkspaceId, bed.ProjectId, "main", Ct))!);
    }

    [Fact]
    public async Task Pin_ThenUnpin_ChangesTheFlag()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");

        Assert.True(await bed.Maintenance.PinAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), pinned: true, Ct));
        Assert.True((await bed.Catalog.DetailAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), Ct))!.Item.Pinned);
        Assert.True(await bed.Maintenance.PinAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), pinned: false, Ct));
        Assert.False((await bed.Catalog.DetailAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), Ct))!.Item.Pinned);
    }

    [Fact]
    public async Task Pin_AnotherWorkspace_IsRefused()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");

        Assert.False(await bed.Maintenance.PinAsync(Guid.NewGuid(), bed.ProjectId, Guid.Parse(kept.Id), pinned: true, Ct));
        Assert.False(await bed.Maintenance.PinAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.NewGuid(), pinned: true, Ct));
    }

    [Fact]
    public async Task Trash_KeptArtifact_LeavesTheCatalogAndCountsTheBytes()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("""{"a":1}""");
        await bed.Maintenance.PinAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), pinned: true, Ct);

        var bytes = await bed.Maintenance.TrashAsync(bed.Host.WorkspaceId, bed.ProjectId, Guid.Parse(kept.Id), Ct);

        Assert.Equal(kept.Size, bytes);
        Assert.Empty((await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter(), Ct))!.Items);
        Assert.Equal(kept.Size, (await bed.Maintenance.UsageAsync(bed.Host.WorkspaceId, Ct)).TrashBytes);
    }

    [Fact]
    public async Task Trash_AnotherWorkspace_IsNull()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");

        Assert.Null(await bed.Maintenance.TrashAsync(Guid.NewGuid(), bed.ProjectId, Guid.Parse(kept.Id), Ct));
        Assert.Single((await bed.Catalog.ListAsync(bed.Host.WorkspaceId, bed.ProjectId, new ArtifactFilter(), Ct))!.Items);
    }

    private static async Task<ArtifactRef> KeepDecisionsAsync(ArtifactTestBed bed, string subject, string answer, string nodeId = "extract")
    {
        var draft = Inferences.Draft(subject, [new Inference($"{subject}.client", "value", "Who is the client?", answer, "model:default") { Anchor = ArtifactHash.OfText(subject) }]);
        return (await bed.Store.PutAsync(bed.At(nodeId), draft, null, Ct))!;
    }
}
