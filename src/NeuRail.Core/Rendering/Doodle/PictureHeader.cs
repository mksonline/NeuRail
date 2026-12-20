using System.Buffers.Binary;

namespace NeuRail.Core.Rendering.Doodle;

/// <summary>
/// Reads a picture's size from its header without decoding it (M13.2): PNG's IHDR, or the first start-of-frame marker
/// of a JPEG. Doodle Video fits pictures by it, and the encoder checks it before decoding.
/// </summary>
public static class PictureHeader
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Whether the bytes start as a PNG.</summary>
    /// <param name="content">The picture.</param>
    /// <returns>Whether it is a PNG.</returns>
    public static bool IsPng(ReadOnlySpan<byte> content) => content.Length >= 8 && content[..8].SequenceEqual(PngSignature);

    /// <summary>A PNG's or JPEG's size in pixels.</summary>
    /// <param name="content">The picture.</param>
    /// <returns>The size, or <see langword="null"/> when it isn't a PNG or JPEG whose size reads.</returns>
    public static (int Width, int Height)? Size(ReadOnlySpan<byte> content)
    {
        if (IsPng(content))
        {
            if (content.Length < 24)
            {
                return null;
            }

            var width = BinaryPrimitives.ReadUInt32BigEndian(content[16..]);
            var height = BinaryPrimitives.ReadUInt32BigEndian(content[20..]);
            return width is > 0 and <= int.MaxValue && height is > 0 and <= int.MaxValue ? ((int)width, (int)height) : null;
        }

        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8)
        {
            return null;
        }

        var at = 2;
        while (at + 9 < content.Length)
        {
            if (content[at] != 0xFF)
            {
                return null;
            }

            var marker = content[at + 1];
            var length = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 2)..]);
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                var height = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 5)..]);
                var width = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 7)..]);
                return width > 0 && height > 0 ? (width, height) : null;
            }

            at += 2 + length;
        }

        return null;
    }
}
