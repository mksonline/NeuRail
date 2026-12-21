using System.Buffers.Binary;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>Reads a PNG's or JPEG's pixel size from its header, so a picture can be cropped to fit without stretching.</summary>
internal static class ImageSize
{
    /// <summary>The picture's width and height in pixels, or null when the header can't be read.</summary>
    public static (int Width, int Height)? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
        {
            var width = BinaryPrimitives.ReadInt32BigEndian(bytes[16..]);
            var height = BinaryPrimitives.ReadInt32BigEndian(bytes[20..]);
            return width > 0 && height > 0 ? (width, height) : null;
        }

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                var marker = bytes[i + 1];
                if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7)
                {
                    i += 2;
                    continue;
                }

                var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 2)..]);
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    var height = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 5)..]);
                    var width = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 7)..]);
                    return width > 0 && height > 0 ? (width, height) : null;
                }

                if (length < 2)
                {
                    return null;
                }

                i += 2 + length;
            }
        }

        return null;
    }
}
