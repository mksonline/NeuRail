using NeuRail.Core.Artifacts;

namespace NeuRail.Core.Tests.Artifacts;

/// <summary><see cref="ArtifactStore.None"/>: finds nothing and keeps nothing, but still checks names, so widgets fail the same everywhere.</summary>
public sealed class ArtifactStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task None_FindsAndKeepsNothing()
    {
        var key = ArtifactKey.Create("parse", 1);

        Assert.Null(await ArtifactStore.None.TryGetAsync(key, Ct));
        Assert.Null(await ArtifactStore.None.TryGetJsonAsync(key, Ct));
        Assert.Null(await ArtifactStore.None.TryGetTextAsync(key, Ct));
        Assert.Null(await ArtifactStore.None.PutAsync(ArtifactDraft.Text(ArtifactFolder.Sources, "acme", "parsed", "x"), Ct));
        Assert.Empty(await ArtifactStore.None.ListAsync(new ArtifactQuery(), Ct));
    }

    [Fact]
    public async Task None_BadName_Throws() =>
        await Assert.ThrowsAsync<ArgumentException>(() => ArtifactStore.None.PutAsync(ArtifactDraft.Text(ArtifactFolder.Sources, "Bad Name", "parsed", "x"), Ct));
}
