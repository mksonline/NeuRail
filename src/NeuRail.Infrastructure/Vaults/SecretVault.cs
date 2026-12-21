using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Vaults;

/// <summary>
/// Encrypts secrets with ASP.NET Core Data Protection (DEC-014), under a purpose of its own for each kind of secret, so
/// a payload of one kind can't be read as another. Only the server ever sees a plain secret: secrets are never returned
/// to the browser, logged or exported.
/// </summary>
/// <remarks>
/// Designed for inheritance: a derived vault passes its own purpose string, which must never change, because every
/// secret stored under the old purpose would become unreadable.
/// </remarks>
public abstract class SecretVault
{
    private readonly IDataProtector _protector;

    /// <summary>Creates the vault.</summary>
    /// <param name="provider">The host's Data Protection provider, whose key ring lives in the data directory.</param>
    /// <param name="purpose">The Data Protection purpose of this kind of secret.</param>
    protected SecretVault(IDataProtectionProvider provider, string purpose)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        _protector = provider.CreateProtector(purpose);
    }

    /// <summary>Encrypts a secret for storage.</summary>
    /// <param name="secret">The plain secret.</param>
    /// <returns>The protected payload.</returns>
    public string Protect(string secret) => _protector.Protect(secret);

    /// <summary>Decrypts a stored secret.</summary>
    /// <param name="protectedSecret">The protected payload.</param>
    /// <returns>The plain secret.</returns>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The payload was tampered with, has another purpose, or its key is gone.</exception>
    public string Unprotect(string protectedSecret) => _protector.Unprotect(protectedSecret);
}
