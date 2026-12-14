using System.Security.Cryptography;
using System.Text.Json;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Reads and writes a stored credential's values: settings as plain JSON, secrets as JSON protected by the vault. Shared
/// by the chat client provider and the credential service (rule of two).
/// </summary>
internal static class CredentialRows
{
    /// <summary>Opens a stored credential: its kind and its values with the secrets decrypted.</summary>
    /// <param name="row">The stored credential.</param>
    /// <param name="kinds">The kinds this server offers.</param>
    /// <param name="vault">Decrypts the secrets.</param>
    /// <returns>The kind and the values.</returns>
    /// <exception cref="WidgetException">The kind is unknown, or the secrets can't be decrypted.</exception>
    public static (ICredentialKind Kind, CredentialValues Values) Open(Credential row, CredentialKindRegistry kinds, CredentialVault vault)
    {
        var kind = kinds.Find(row.Kind) ?? throw new WidgetException(
            $"The credential \"{row.Name}\" has the kind \"{row.Kind}\", which this server doesn't offer.",
            "Create the credential again with one of the available kinds.");
        return (kind, new CredentialValues(ReadSettings(row), ReadSecrets(row, vault)));
    }

    /// <summary>Reads a credential's non-secret values.</summary>
    /// <param name="row">The stored credential.</param>
    /// <returns>The values by field id.</returns>
    public static Dictionary<string, string> ReadSettings(Credential row) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(row.Settings) ?? [];

    /// <summary>Decrypts a credential's secret values.</summary>
    /// <param name="row">The stored credential.</param>
    /// <param name="vault">Decrypts the secrets.</param>
    /// <returns>The secrets by field id; empty when there are none.</returns>
    /// <exception cref="WidgetException">The secrets can't be decrypted, for example after the key ring was replaced.</exception>
    public static Dictionary<string, string> ReadSecrets(Credential row, CredentialVault vault)
    {
        if (row.ProtectedSecrets is null)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(vault.Unprotect(row.ProtectedSecrets)) ?? [];
        }
        catch (CryptographicException)
        {
            throw new WidgetException(
                $"The secrets of the credential \"{row.Name}\" can't be read on this server.",
                "Enter them again under Credentials; this happens when the server's data protection keys were replaced.");
        }
    }

    /// <summary>Protects secret values for storage.</summary>
    /// <param name="secrets">The secrets by field id.</param>
    /// <param name="vault">Encrypts them.</param>
    /// <returns>The protected JSON, or <see langword="null"/> when there are no secrets.</returns>
    public static string? ProtectSecrets(IReadOnlyDictionary<string, string> secrets, CredentialVault vault) =>
        secrets.Count == 0 ? null : vault.Protect(JsonSerializer.Serialize(secrets));
}
