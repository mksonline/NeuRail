using NeuRail.Infrastructure.Mail;

namespace NeuRail.Infrastructure.Tests.Mail;

/// <summary>Only bare addresses are accepted, so typed text can't reach a mail header (DEC-036).</summary>
public sealed class MailAddressesTests
{
    [Theory]
    [InlineData("ada@neurail.test", "ada@neurail.test")]
    [InlineData("  ada@neurail.test ", "ada@neurail.test")]
    public void TryNormalize_BareAddress_ReturnsItTrimmed(string input, string expected)
    {
        Assert.True(MailAddresses.TryNormalize(input, out var address));
        Assert.Equal(expected, address);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("\"Anyone\" <ada@neurail.test>")]
    [InlineData("Ada <ada@neurail.test>")]
    public void TryNormalize_NotABareAddress_IsRefused(string? input)
    {
        Assert.False(MailAddresses.TryNormalize(input, out var address));
        Assert.Null(address);
    }

    [Fact]
    public void TryNormalize_TooLong_IsRefused() =>
        Assert.False(MailAddresses.TryNormalize(new string('a', MailAddresses.MaxLength - 11) + "@example.com", out _));
}
