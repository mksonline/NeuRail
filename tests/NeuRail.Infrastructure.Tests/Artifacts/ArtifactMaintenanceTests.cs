using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Artifacts;
using NeuRail.Infrastructure.Artifacts;

namespace NeuRail.Infrastructure.Tests.Artifacts;

/// <summary>
/// Sweep, quota and Clear cache (DEC-092, spec §7): what recent runs used is kept, the rest goes to the trash after a grace
/// period, the trash is deleted after 7 days, and the quota evicts renders before sources and never inferences.
/// </summary>
public sealed class ArtifactMaintenanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sweep_UnusedWithinTheGracePeriod_KeepsIt()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}");
        bed.Host.Time.Advance(TimeSpan.FromMinutes(30));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(new SweepResult(0, 0, 0), result);
    }

    [Fact]
    public async Task Sweep_UnusedAfterTheGracePeriod_MovesItToTheTrash()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");
        bed.Host.Time.Advance(TimeSpan.FromHours(2));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(1, result.Trashed);
        var root = bed.Store.WorkspaceFolder(bed.Host.WorkspaceId);
        Assert.Single(Directory.EnumerateFiles(Path.Join(root, "trash"), FileOf(kept), SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(Path.Join(root, "projects"), FileOf(kept), SearchOption.AllDirectories));
        var usage = await bed.Maintenance.UsageAsync(bed.Host.WorkspaceId, Ct);
        Assert.Empty(usage.Items);
        Assert.Equal(kept.Size, usage.TrashBytes);
    }

    [Fact]
    public async Task Sweep_UsedByTheLastRuns_KeepsOnlyWhatThoseRunsUsed()
    {
        await using var bed = await ArtifactTestBed.StartAsync(options => options.KeepRuns = 1);
        var old = await bed.KeepAsync("""{"v":1}""");
        await bed.UseAsync(old, "run-1");
        bed.Host.Time.Advance(TimeSpan.FromMinutes(1));
        var fresh = await bed.KeepAsync("""{"v":2}""");
        await bed.UseAsync(fresh, "run-2");
        bed.Host.Time.Advance(TimeSpan.FromHours(2));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(1, result.Trashed);
        Assert.Equal(fresh.Id, Assert.Single(await bed.Store.ListAsync(bed.At(), new ArtifactQuery(), Ct)).Id);
    }

    [Fact]
    public async Task Sweep_TrashOlderThanSevenDays_DeletesIt()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");
        bed.Host.Time.Advance(TimeSpan.FromHours(2));
        await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);
        bed.Host.Time.Advance(TimeSpan.FromDays(8));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(1, result.Deleted);
        Assert.Empty(Directory.EnumerateFiles(bed.Store.WorkspaceFolder(bed.Host.WorkspaceId), FileOf(kept), SearchOption.AllDirectories));
        Assert.Equal(0, (await bed.Maintenance.UsageAsync(bed.Host.WorkspaceId, Ct)).TrashBytes);
    }

    [Fact]
    public async Task Sweep_OverTheQuota_EvictsRendersBeforeSourcesAndNeverInferences()
    {
        await using var bed = await ArtifactTestBed.StartAsync(options =>
        {
            options.QuotaGigabytes = 0.001; // the least quota, about 1 MB
            options.KeepRuns = 5;
        });
        var facts = await KeepBinaryAsync(bed, ArtifactFolder.Inferences, "facts");
        var parsed = await KeepBinaryAsync(bed, ArtifactFolder.Sources, "parsed");
        var preview = await KeepBinaryAsync(bed, ArtifactFolder.Renders, "preview");
        foreach (var artifact in new[] { facts, parsed, preview })
        {
            await bed.UseAsync(artifact, "run-1");
        }

        bed.Host.Time.Advance(TimeSpan.FromHours(2));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(2, result.Evicted);
        Assert.Equal(facts.Id, Assert.Single(await bed.Store.ListAsync(bed.At(), new ArtifactQuery(), Ct)).Id);
    }

    [Fact]
    public async Task Sweep_OverTheQuota_EvictsFilesLast()
    {
        await using var bed = await ArtifactTestBed.StartAsync(options =>
        {
            options.QuotaGigabytes = 0.001;
            options.KeepRuns = 5;
        });
        var deck = await KeepBinaryAsync(bed, ArtifactFolder.Files, "deck");
        var parsed = await KeepBinaryAsync(bed, ArtifactFolder.Sources, "parsed");
        var preview = await KeepBinaryAsync(bed, ArtifactFolder.Renders, "preview");
        foreach (var artifact in new[] { deck, parsed, preview })
        {
            await bed.UseAsync(artifact, "run-1");
        }

        bed.Host.Time.Advance(TimeSpan.FromHours(2));

        var result = await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct);

        Assert.Equal(2, result.Evicted);
        Assert.Equal(deck.Id, Assert.Single(await bed.Store.ListAsync(bed.At(), new ArtifactQuery(), Ct)).Id);
    }

    [Fact]
    public async Task Sweep_PinnedArtifact_IsKept()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var kept = await bed.KeepAsync("{}");
        await using (var scope = bed.Host.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NeuRail.Infrastructure.Data.NeuRailDbContext>();
            (await db.Artifacts.FindAsync([Guid.Parse(kept.Id)], Ct))!.Pinned = true;
            await db.SaveChangesAsync(Ct);
        }

        bed.Host.Time.Advance(TimeSpan.FromHours(2));

        Assert.Equal(0, (await bed.Maintenance.SweepAsync(bed.Host.WorkspaceId, Ct)).Trashed);
    }

    [Fact]
    public async Task Clear_RendersOnly_TrashesOnlyRenders()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}", ArtifactFolder.Inferences, kind: "facts");
        var preview = await bed.KeepAsync("[]", ArtifactFolder.Renders, kind: "preview");

        var cleared = await bed.Maintenance.ClearAsync(bed.Host.WorkspaceId, bed.ProjectId, rendersOnly: true, Ct);

        Assert.Equal((1, preview.Size), cleared);
        var usage = await bed.Maintenance.UsageAsync(bed.Host.WorkspaceId, Ct);
        var item = Assert.Single(usage.Items);
        Assert.Equal((ArtifactFolder.Inferences, "facts", "Quarterly Reports", "extract-extract"), (item.Folder, item.Kind, item.ProjectName, item.Widget));
    }

    [Fact]
    public async Task Clear_ProjectOfAnotherWorkspace_IsNull()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}");

        Assert.Null(await bed.Maintenance.ClearAsync(Guid.NewGuid(), bed.ProjectId, rendersOnly: false, Ct));
        Assert.Single((await bed.Maintenance.UsageAsync(bed.Host.WorkspaceId, Ct)).Items);
    }

    [Fact]
    public async Task Usage_AnotherWorkspace_SeesNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        await bed.KeepAsync("{}");

        var usage = await bed.Maintenance.UsageAsync(Guid.NewGuid(), Ct);

        Assert.Empty(usage.Items);
        Assert.Equal(0, usage.KeptBytes);
    }

    private static string FileOf(ArtifactRef kept) => ArtifactNames.FileName(kept.Subject, kept.Kind, kept.Qualifier, kept.Hash, kept.MediaType);

    // Binary, so it isn't scanned for secrets: a scan of a large text can time out under load, and then it isn't kept.
    private static async Task<ArtifactRef> KeepBinaryAsync(ArtifactTestBed bed, ArtifactFolder folder, string kind)
    {
        var kept = await bed.Store.PutAsync(bed.At(), new ArtifactDraft(folder, "acme", kind, "image/png", new byte[600_000]), null, Ct);
        return Assert.IsType<ArtifactRef>(kept);
    }
}
