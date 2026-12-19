using NeuRail.Core.Security;

namespace NeuRail.Core.Tests.Security;

/// <summary>
/// Detection and redaction share one set of provider key shapes (DEC-080): this golden list feeds one sample per shape
/// to both, so a shape added to one and not the other fails here.
/// </summary>
public sealed class SecretTextTests
{
    public static TheoryData<string> ProviderKeys =>
    [
        "sk-abcdefghijklmnop1234",
        "AKIAABCDEFGHIJKLMNOP",
        "ghp_abcdefghijklmnopqrstuvwxyz0123456789",
        "xoxb-1234567890-abcdef",
        "AIzaSyA1234567890abcdefghijklmnopqrstuv",
    ];

    public static TheoryData<string> Shown =>
    [
        "Bearer abcdefghijklmnopqrstuvwxyz",
        "-----BEGIN RSA PRIVATE KEY-----\nMIIEpAIBAAKCAQEA\n-----END RSA PRIVATE KEY-----",
    ];

    [Theory]
    [MemberData(nameof(ProviderKeys))]
    public void LooksSecretAndRedact_ProviderKey_BothMatch(string key)
    {
        var text = $"The key is {key} today.";

        Assert.True(SecretText.LooksSecret(text));
        Assert.Equal($"The key is {SecretText.Mask} today.", SecretText.Redact(text));
    }

    [Theory]
    [MemberData(nameof(Shown))]
    public void LooksSecretAndRedact_BearerTokenOrPrivateKey_BothMatch(string secret)
    {
        Assert.True(SecretText.LooksSecret(secret));
        Assert.Equal(SecretText.Mask, SecretText.Redact(secret));
    }

    [Theory]
    [InlineData("Server=db;Password=hunter2;")]
    [InlineData("https://user:pass@example.com/")]
    public void Redact_ConnectionStringOrUrlPassword_IsDetectedButKept(string text)
    {
        // Ordinary text has "Server=…;" and URLs, so only an ontology refuses them; previews keep them.
        Assert.True(SecretText.LooksSecret(text));
        Assert.Equal(text, SecretText.Redact(text));
    }

    [Fact]
    public void LooksSecretAndRedact_OrdinaryText_NeitherMatches()
    {
        const string text = "Revenue rose 12% in the north region.";

        Assert.False(SecretText.LooksSecret(text));
        Assert.Same(text, SecretText.Redact(text));
    }

    [Fact]
    public void Redact_KnownValues_ReplacesThoseOfFourCharactersOrMore()
    {
        Assert.Equal("a [redacted] b abc", SecretText.Redact("a s3cr3t b abc", ["s3cr3t", "abc"[..2]]));
    }
}
