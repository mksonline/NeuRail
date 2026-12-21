using System.Security.Cryptography;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Tests.Vaults;

/// <summary>API key values are encrypted under a purpose of their own (R1.39, DEC-042).</summary>
public sealed class ApiKeyVaultTests
{
    [Fact]
    public void Protect_Value_IsUnreadableButComesBack()
    {
        var vault = new ApiKeyVault(new EphemeralDataProtectionProvider());

        var stored = vault.Protect("sk-test-123");

        Assert.DoesNotContain("sk-test-123", stored, StringComparison.Ordinal);
        Assert.Equal("sk-test-123", vault.Unprotect(stored));
    }

    [Fact]
    public void Unprotect_CredentialSecret_Throws()
    {
        var provider = new EphemeralDataProtectionProvider();
        var credentialSecret = new CredentialVault(provider).Protect("sk-test-123");

        Assert.ThrowsAny<CryptographicException>(() => new ApiKeyVault(provider).Unprotect(credentialSecret));
    }

    [Fact]
    public void Unprotect_ApiKeyValueAsCredential_Throws()
    {
        var provider = new EphemeralDataProtectionProvider();
        var value = new ApiKeyVault(provider).Protect("sk-test-123");

        Assert.ThrowsAny<CryptographicException>(() => new CredentialVault(provider).Unprotect(value));
    }

    [Fact]
    public void Purposes_AreDistinct()
    {
        Assert.NotEqual(CredentialVault.Purpose, ApiKeyVault.Purpose);
    }

    [Fact]
    public void Constructor_NullProvider_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ApiKeyVault(null!));
    }
}
