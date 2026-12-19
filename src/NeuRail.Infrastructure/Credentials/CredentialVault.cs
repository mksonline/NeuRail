using NeuRail.Infrastructure.Vaults;
using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Encrypts credential secrets (DEC-014). Only the vault reads a secret back, and only the server ever sees one: secrets
/// are never returned to the browser, logged or exported.
/// </summary>
/// <param name="provider">The host's Data Protection provider, whose key ring lives in the data directory.</param>
public sealed class CredentialVault(IDataProtectionProvider provider) : SecretVault(provider, Purpose)
{
    /// <summary>The Data Protection purpose; changing it would make every stored secret unreadable.</summary>
    public const string Purpose = "Flowchemy.Credentials.v1"; // Old Flowchemy name kept (DEC-061): stored values only decrypt under this Data Protection purpose
}
