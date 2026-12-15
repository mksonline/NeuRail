using NeuRail.Web.Hosting;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>The return-address check of the sign-in page: only paths on this site pass (no open redirect).</summary>
public sealed class LocalUrlTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/projects")]
    [InlineData("/projects/1?tab=files#top")]
    [InlineData("/%2F%2Fevil.example")]
    public void IsLocal_PathOnThisSite_IsTrue(string url) => Assert.True(LocalUrl.IsLocal(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("projects")]
    [InlineData("~/projects")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("https://evil.example/")]
    [InlineData("/\t/evil.example")]
    [InlineData("/\r\n/evil.example")]
    [InlineData("/projects\u0000")]
    public void IsLocal_AnyOtherAddress_IsFalse(string? url) => Assert.False(LocalUrl.IsLocal(url));

    [Fact]
    public void OrRoot_LocalAddress_IsKept() => Assert.Equal("/projects", LocalUrl.OrRoot("/projects"));

    [Fact]
    public void OrRoot_OtherAddress_IsRoot() => Assert.Equal("/", LocalUrl.OrRoot("/\t/evil.example"));
}
