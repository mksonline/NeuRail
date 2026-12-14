using System.Security.Cryptography;
using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Tests.Vaults;

/// <summary>Document store tokens are encrypted under a purpose of their own (R1.40, DEC-043).</summary>
public sealed class DocumentStoreVaultTests
{
    [Fact]
    public void Protect_Token_IsUnreadableButComesBack()
    {
        var vault = new DocumentStoreVault(new EphemeralDataProtectionProvider());

        var stored = vault.Protect("refresh-123");

        Assert.DoesNotContain("refresh-123", stored, StringComparison.Ordinal);
        Assert.Equal("refresh-123", vault.Unprotect(stored));
    }

    [Fact]
    public void Unprotect_ApiKeyValue_Throws()
    {
        var provider = new EphemeralDataProtectionProvider();
        var apiKey = new ApiKeyVault(provider).Protect("sk-123");

        Assert.ThrowsAny<CryptographicException>(() => new DocumentStoreVault(provider).Unprotect(apiKey));
        Assert.NotEqual(ApiKeyVault.Purpose, DocumentStoreVault.Purpose);
    }
}
