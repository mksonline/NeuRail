using System.Security.Cryptography;
using System.Text;

namespace NeuRail.Core.Artifacts;

/// <summary>Content hashes of artifacts (DEC-092): SHA-256 as lowercase hexadecimal, and its first 8 digits for names.</summary>
public static class ArtifactHash
{
    /// <summary>The digits of a hash a file name or display id keeps.</summary>
    public const int ShortLength = 8;

    /// <summary>The SHA-256 of some bytes.</summary>
    /// <param name="content">The bytes.</param>
    /// <returns>The hash, 64 lowercase hexadecimal digits.</returns>
    public static string Of(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>The SHA-256 of a text's UTF-8 bytes.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The hash.</returns>
    public static string OfText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Of(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The first <see cref="ShortLength"/> digits of a hash, as names and ids show it.</summary>
    /// <param name="hash">A full hash.</param>
    /// <returns>The short hash.</returns>
    public static string Short(string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        return hash.Length <= ShortLength ? hash : hash[..ShortLength];
    }

    /// <summary>Whether a text is a full hash: 64 lowercase hexadecimal digits.</summary>
    /// <param name="hash">The text.</param>
    /// <returns><see langword="true"/> for a full hash.</returns>
    public static bool IsHash(string? hash) => hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
