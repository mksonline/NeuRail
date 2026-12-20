using Microsoft.Extensions.DependencyInjection;
using NeuRail.Infrastructure.Artifacts;

namespace NeuRail.Infrastructure.Tests.Artifacts;

/// <summary>Source fingerprints (DEC-092): a file's hash is reused while its size and modified time stay the same.</summary>
public sealed class SourceFingerprintsTests
{
    private static readonly DateTimeOffset Modified = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Find_SameSizeAndTime_GivesTheSavedHash()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, Modified, null, new string('a', 64), Ct);

        Assert.Equal(new string('a', 64), await fingerprints.FindAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, Modified, null, Ct));
    }

    [Fact]
    public async Task Find_ChangedSizeOrTimeOrWorkspace_GivesNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, Modified, null, new string('a', 64), Ct);

        Assert.Null(await fingerprints.FindAsync(bed.Host.WorkspaceId, "Docs", "a.md", 11, Modified, null, Ct));
        Assert.Null(await fingerprints.FindAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, Modified.AddSeconds(1), null, Ct));
        Assert.Null(await fingerprints.FindAsync(Guid.NewGuid(), "Docs", "a.md", 10, Modified, null, Ct));
    }

    [Fact]
    public async Task Save_Again_ReplacesTheHash()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, Modified, null, new string('a', 64), Ct);

        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Docs", "a.md", 12, Modified.AddMinutes(1), null, new string('b', 64), Ct);

        Assert.Equal(new string('b', 64), await fingerprints.FindAsync(bed.Host.WorkspaceId, "Docs", "a.md", 12, Modified.AddMinutes(1), null, Ct));
    }

    [Fact]
    public async Task Find_NoTimeAndNoETag_GivesNothing()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, null, null, new string('a', 64), Ct);

        Assert.Null(await fingerprints.FindAsync(bed.Host.WorkspaceId, "Docs", "a.md", 10, null, null, Ct));
    }

    [Fact]
    public async Task Find_ByETag_GivesTheHashWhileTheTagIsTheSame()
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        await fingerprints.SaveAsync(bed.Host.WorkspaceId, "Drive", "a.md", 10, null, "v1", new string('a', 64), Ct);

        Assert.Equal(new string('a', 64), await fingerprints.FindAsync(bed.Host.WorkspaceId, "Drive", "a.md", 10, null, "v1", Ct));
        Assert.Null(await fingerprints.FindAsync(bed.Host.WorkspaceId, "Drive", "a.md", 10, null, "v2", Ct));
    }

    [Theory]
    [InlineData(300, 10, 0)]
    [InlineData(5, 5000, 0)]
    [InlineData(5, 10, 300)]
    public async Task Save_OverTheLimits_KeepsNothing(int storeLength, int pathLength, int etagLength)
    {
        await using var bed = await ArtifactTestBed.StartAsync();
        var fingerprints = bed.Host.Services.GetRequiredService<SourceFingerprints>();
        var store = new string('s', storeLength);
        var path = new string('p', pathLength);
        var etag = etagLength == 0 ? null : new string('e', etagLength);

        await fingerprints.SaveAsync(bed.Host.WorkspaceId, store, path, 10, Modified, etag, new string('a', 64), Ct);

        Assert.Null(await fingerprints.FindAsync(bed.Host.WorkspaceId, store, path, 10, Modified, etag, Ct));
    }
}
