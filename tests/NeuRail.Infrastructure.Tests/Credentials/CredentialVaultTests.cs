using System.Security.Cryptography;
using NeuRail.Infrastructure.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Tests.Credentials;

public sealed class CredentialVaultTests
{
    [Fact]
    public void Protect_Secret_IsUnreadableButComesBack()
    {
        var vault = new CredentialVault(new EphemeralDataProtectionProvider());

        var stored = vault.Protect("sk-test-123");

        Assert.DoesNotContain("sk-test-123", stored, StringComparison.Ordinal);
        Assert.Equal("sk-test-123", vault.Unprotect(stored));
    }

    [Fact]
    public void Unprotect_PayloadOfAnotherPurpose_Throws()
    {
        var provider = new EphemeralDataProtectionProvider();
        var otherPurpose = provider.CreateProtector("NeuRail.Something.Else").Protect("sk-test-123");

        Assert.ThrowsAny<CryptographicException>(() => new CredentialVault(provider).Unprotect(otherPurpose));
    }

    [Fact]
    public void Constructor_NullProvider_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new CredentialVault(null!));
    }
}
