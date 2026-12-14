using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Vaults;

/// <summary>
/// Encrypts document store tokens, such as a OneDrive refresh token (R1.40, owner decision Q20, DEC-043). A token is read
/// back only on the server, to reach the store; no endpoint ever returns it.
/// </summary>
/// <param name="provider">The host's Data Protection provider, whose key ring lives in the data directory.</param>
public sealed class DocumentStoreVault(IDataProtectionProvider provider) : SecretVault(provider, Purpose)
{
    /// <summary>The Data Protection purpose; changing it would make every stored token unreadable.</summary>
    public const string Purpose = "Flowchemy.DocumentStores.v1"; // Old Flowchemy name kept (DEC-061): stored values only decrypt under this Data Protection purpose
}
