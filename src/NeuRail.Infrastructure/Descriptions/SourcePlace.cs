using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// Where a source really is: which server and database a credential opens, or which folder a store does. Two places are
/// compared by their hash, so none is stored. A name says nothing of it: a credential can be pointed at another database.
/// </summary>
internal static class SourcePlace
{
    /// <summary>The place of a store.</summary>
    /// <param name="store">The store.</param>
    /// <returns>The place's hash.</returns>
    public static string Of(DocumentStore store) =>
        Hash([store.Kind.ToString(), store.Root, store.Folder, store.Account, store.Kind == DocumentStoreKind.Uploaded ? store.Id.ToString() : null]);

    /// <summary>The hash of what makes up a place.</summary>
    /// <param name="parts">The parts, in a fixed order.</param>
    /// <returns>The hash.</returns>
    public static string Hash(IEnumerable<string?> parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts))));
}
