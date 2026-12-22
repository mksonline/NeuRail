namespace NeuRail.Web.Tests;

/// <summary>The test server gives its memory back (see <see cref="RateLimiterRelease"/>).</summary>
public sealed class RateLimiterReleaseTests
{
    [Fact]
    public async Task Release_AStartedServer_FindsTheMiddlewaresOwnLimiter()
    {
        await using var app = new NeuRailAppFactory();

        // Zero means ASP.NET Core moved the field: the suite still passes, but grows by some 15 MB for every host.
        Assert.NotEqual(0, RateLimiterRelease.Release(app.Server));
    }
}
