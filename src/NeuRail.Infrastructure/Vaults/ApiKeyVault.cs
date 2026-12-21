using Microsoft.AspNetCore.DataProtection;

namespace NeuRail.Infrastructure.Vaults;

/// <summary>
/// Encrypts the values of API keys (R1.39, owner decision Q19, DEC-042). A value is read back only on the server, when
/// a run fills <c>$api:Name</c> in (M7); no endpoint ever returns it.
/// </summary>
/// <param name="provider">The host's Data Protection provider, whose key ring lives in the data directory.</param>
public sealed class ApiKeyVault(IDataProtectionProvider provider) : SecretVault(provider, Purpose)
{
    /// <summary>The Data Protection purpose; changing it would make every stored value unreadable.</summary>
    public const string Purpose = "Flowchemy.ApiKeys.v1"; // Old Flowchemy name kept (DEC-061): stored values only decrypt under this Data Protection purpose
}
