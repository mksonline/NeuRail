using NeuRail.Infrastructure.ApiKeys;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Tests.ApiKeys;

/// <summary>The hosts an API key is bound to (R1.51, DEC-047).</summary>
public sealed class ApiKeyHostsTests
{
    [Fact]
    public void TryParse_TypedHosts_NormalizesAndDropsDuplicates()
    {
        Assert.True(ApiKeyHosts.TryParse("API.OpenAI.com, https://api.openai.com/v1\n*.Example.com  bücher.de\r\n", out var hosts, out var problem));

        Assert.Null(problem);
        Assert.Equal(["api.openai.com", "*.example.com", "xn--bcher-kva.de"], hosts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void TryParse_Nothing_IsNoHosts(string? text)
    {
        Assert.True(ApiKeyHosts.TryParse(text, out var hosts, out _));
        Assert.Empty(hosts);
        Assert.Null(ApiKeyHosts.Write(hosts));
    }

    [Theory]
    [InlineData("api.*.com")]
    [InlineData("*.*.example.com")]
    [InlineData("example.com/path")]
    [InlineData("example.com:8443")]
    [InlineData("ftp://example.com")]
    [InlineData("https://user:pass@example.com")]
    [InlineData("*.https://example.com")]
    [InlineData("*.10.0.0.1")]
    [InlineData("exa%mple.com")]
    public void TryParse_NotAHost_SaysWhich(string text)
    {
        Assert.False(ApiKeyHosts.TryParse(text, out _, out var problem));

        Assert.Contains("isn't a host name", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TryParse_TooMany_IsRefused()
    {
        var text = string.Join('\n', Enumerable.Range(0, ApiKey.MaxHosts + 1).Select(i => $"h{i}.example.com"));

        Assert.False(ApiKeyHosts.TryParse(text, out _, out var problem));
        Assert.Contains($"at most {ApiKey.MaxHosts}", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("api.openai.com", true)]
    [InlineData("API.OPENAI.COM.", true)]
    [InlineData("evil.com", false)]
    [InlineData("api.openai.com.evil.com", false)]
    [InlineData("eu.example.com", true)]
    [InlineData("a.b.example.com", true)]
    [InlineData("example.com", false)]
    [InlineData("notexample.com", false)]
    [InlineData(null, false)]
    public void Allows_BoundKey_OnlyItsHosts(string? host, bool expected) =>
        Assert.Equal(expected, ApiKeyHosts.Allows(["api.openai.com", "*.example.com"], host));

    [Theory]
    [InlineData("anything.com")]
    [InlineData(null)]
    public void Allows_KeyWithoutHosts_Nowhere(string? host) => Assert.False(ApiKeyHosts.Allows([], host)); // the owner, 2026-12-11

    [Fact]
    public void ReadWrite_Hosts_RoundTrip()
    {
        IReadOnlyList<string> hosts = ["api.openai.com", "*.example.com"];

        Assert.Equal(hosts, ApiKeyHosts.Read(ApiKeyHosts.Write(hosts)));
    }
}
