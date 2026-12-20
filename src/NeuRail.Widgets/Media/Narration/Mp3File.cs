using System.Buffers.Binary;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>An MP3's audio frames: the bytes, how many frames, and their format.</summary>
/// <param name="Frames">The frames' bytes, back to back, with no tag and no Xing frame.</param>
/// <param name="FrameCount">How many frames.</param>
/// <param name="SampleRate">Samples per second.</param>
/// <param name="SamplesPerFrame">Samples in each frame (1152 for MPEG-1, 576 for MPEG-2 and 2.5).</param>
/// <param name="Channels">1 for mono, 2 otherwise.</param>
internal sealed record Mp3Audio(ReadOnlyMemory<byte> Frames, int FrameCount, int SampleRate, int SamplesPerFrame, int Channels)
{
    /// <summary>How long it plays.</summary>
    public TimeSpan Duration => SampleRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)FrameCount * SamplesPerFrame / SampleRate);
}

/// <summary>
/// Reads and joins MPEG audio Layer III files (M13.3 plan §4 "Audio", R3.25): each chapter is its own constant-bit-rate
/// MP3, and the narration is their frames back to back, so a changed chapter never re-encodes the others. A leading ID3v2
/// tag, a Xing, Info or VBRI frame and a trailing ID3v1 or APE tag are left out; anything else that isn't a frame stops
/// the read with an error, within the file's bounds.
/// </summary>
internal static class Mp3File
{
    /// <summary>The largest MP3 read or joined, in bytes.</summary>
    public const int MaxBytes = 512 * 1024 * 1024;

    private static readonly int[] Mpeg1Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];

    /// <summary>One frame header's values.</summary>
    /// <param name="Length">The frame's length in bytes.</param>
    /// <param name="SampleRate">Samples per second.</param>
    /// <param name="SamplesPerFrame">Samples in the frame.</param>
    /// <param name="Channels">1 or 2.</param>
    /// <param name="Mpeg1">Whether it is MPEG-1.</param>
    /// <param name="Crc">Whether a CRC follows the header.</param>
    internal readonly record struct FrameHeader(int Length, int SampleRate, int SamplesPerFrame, int Channels, bool Mpeg1, bool Crc);

    /// <summary>Reads a Layer III frame header.</summary>
    /// <param name="header">At least 4 bytes.</param>
    /// <returns>The header, or null when the bytes aren't one.</returns>
    internal static FrameHeader? Header(ReadOnlySpan<byte> header)
    {
        if (header.Length < 4 || header[0] != 0xFF || (header[1] & 0xE0) != 0xE0)
        {
            return null;
        }

        var version = (header[1] >> 3) & 3; // 0 = MPEG-2.5, 2 = MPEG-2, 3 = MPEG-1
        var layer = (header[1] >> 1) & 3; // 1 = Layer III
        var bitrateIndex = header[2] >> 4;
        var rateIndex = (header[2] >> 2) & 3;
        if (version == 1 || layer != 1 || bitrateIndex is 0 or 15 || rateIndex == 3)
        {
            return null;
        }

        var mpeg1 = version == 3;
        var rate = (mpeg1 ? new[] { 44100, 48000, 32000 } : [22050, 24000, 16000])[rateIndex] / (version == 0 ? 2 : 1);
        var bitrate = (mpeg1 ? Mpeg1Bitrates : Mpeg2Bitrates)[bitrateIndex] * 1000;
        var padding = (header[2] >> 1) & 1;
        var samples = mpeg1 ? 1152 : 576;
        var length = (samples / 8 * bitrate / rate) + padding;
        var channels = (header[3] >> 6) == 3 ? 1 : 2;
        return new FrameHeader(length, rate, samples, channels, mpeg1, (header[1] & 1) == 0);
    }

    /// <summary>Reads an MP3's frames.</summary>
    /// <param name="mp3">The file's bytes.</param>
    /// <returns>The frames.</returns>
    /// <exception cref="WidgetException">It isn't an MP3, is too large, or its frames differ in format.</exception>
    public static Mp3Audio Read(ReadOnlyMemory<byte> mp3)
    {
        var span = mp3.Span;
        if (span.Length > MaxBytes)
        {
            throw Bad("is too large");
        }

        var position = TagLength(span);
        var start = -1;
        var end = position;
        var count = 0;
        FrameHeader? first = null;
        while (position + 4 <= span.Length)
        {
            if (Header(span[position..]) is not { } header || position + header.Length > span.Length)
            {
                if (count > 0 && IsTrailer(span[position..]))
                {
                    break;
                }

                if (count > 0 && position + 4 <= span.Length && Header(span[position..]) is { } cut && position + cut.Length > span.Length)
                {
                    break; // a frame cut short at the end: left out
                }

                throw Bad("has something that isn't an MPEG audio frame");
            }

            if (first is { } format && (format.SampleRate != header.SampleRate || format.Channels != header.Channels))
            {
                throw Bad("changes its sample rate or channels part way");
            }

            if (first is null && IsInfoFrame(span.Slice(position, header.Length), header))
            {
                first = header;
                position += header.Length;
                continue;
            }

            first ??= header;
            if (start < 0)
            {
                start = position;
            }

            position += header.Length;
            end = position;
            count++;
        }

        if (first is not { } found)
        {
            throw Bad("has no audio frames");
        }

        return new Mp3Audio(start < 0 ? ReadOnlyMemory<byte>.Empty : mp3[start..end], count, found.SampleRate, found.SamplesPerFrame, found.Channels);
    }

    /// <summary>Joins MP3s of one format frame by frame.</summary>
    /// <param name="parts">The parts, in order.</param>
    /// <returns>The joined frames and each part's frames, in order.</returns>
    /// <exception cref="WidgetException">The parts differ in format or are too large together.</exception>
    public static (Mp3Audio Joined, IReadOnlyList<Mp3Audio> Parts) Join(IReadOnlyList<ReadOnlyMemory<byte>> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0)
        {
            throw new WidgetException("There are no chapters to join.", "Check that the input has text and that Part to narrate leaves something.");
        }

        var read = parts.Select(Read).ToList();
        if (read.Any(part => part.SampleRate != read[0].SampleRate || part.Channels != read[0].Channels || part.SamplesPerFrame != read[0].SamplesPerFrame))
        {
            throw Bad("chapters have different formats");
        }

        var total = read.Sum(part => (long)part.Frames.Length);
        if (total > MaxBytes)
        {
            throw Bad("is too large");
        }

        var buffer = new byte[total];
        var at = 0;
        foreach (var part in read)
        {
            part.Frames.Span.CopyTo(buffer.AsSpan(at));
            at += part.Frames.Length;
        }

        return (new Mp3Audio(buffer, read.Sum(part => part.FrameCount), read[0].SampleRate, read[0].SamplesPerFrame, read[0].Channels), read);
    }

    // The length of a leading ID3v2 tag (with its footer), or 0.
    private static int TagLength(ReadOnlySpan<byte> span)
    {
        if (span.Length < 10 || !span[..3].SequenceEqual("ID3"u8))
        {
            return 0;
        }

        var size = (span[6] << 21) | (span[7] << 14) | (span[8] << 7) | span[9];
        var length = 10 + size + ((span[5] & 0x10) != 0 ? 10 : 0);
        return length > span.Length ? throw Bad("has a broken ID3 tag") : length;
    }

    private static bool IsTrailer(ReadOnlySpan<byte> rest) =>
        (rest.Length >= 3 && rest[..3].SequenceEqual("TAG"u8)) || (rest.Length >= 8 && rest[..8].SequenceEqual("APETAGEX"u8)) || rest.IndexOfAnyExcept((byte)0) < 0;

    // A Xing or Info frame (after the side information) or a VBRI frame (32 bytes after the header) holds no audio.
    private static bool IsInfoFrame(ReadOnlySpan<byte> frame, FrameHeader header)
    {
        var side = header.Mpeg1 ? (header.Channels == 1 ? 17 : 32) : (header.Channels == 1 ? 9 : 17);
        var at = 4 + (header.Crc ? 2 : 0) + side;
        if (frame.Length >= at + 4 && (frame.Slice(at, 4).SequenceEqual("Xing"u8) || frame.Slice(at, 4).SequenceEqual("Info"u8)))
        {
            return true;
        }

        return frame.Length >= 40 && frame.Slice(36, 4).SequenceEqual("VBRI"u8);
    }

    private static WidgetException Bad(string what) =>
        new($"The narration's MP3 {what}.", "Check FFmpeg on the Environment page; NeuRail joins constant-bit-rate MP3s.");

    /// <summary>The first frame header of a constant-bit-rate MP3 of a format, for tests and stand-in files.</summary>
    /// <param name="sampleRate">44100, 48000, 32000, 22050, 24000 or 16000.</param>
    /// <param name="bitrateKbps">A Layer III bit rate of that version.</param>
    /// <param name="mono">Whether it is mono.</param>
    /// <returns>The 4 header bytes.</returns>
    internal static byte[] HeaderBytes(int sampleRate, int bitrateKbps, bool mono)
    {
        var mpeg1 = sampleRate is 44100 or 48000 or 32000;
        var rates = mpeg1 ? new[] { 44100, 48000, 32000 } : [22050, 24000, 16000];
        var bitrateIndex = Array.IndexOf(mpeg1 ? Mpeg1Bitrates : Mpeg2Bitrates, bitrateKbps);
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)(mpeg1 ? 0xFFFB : 0xFFF3));
        bytes[2] = (byte)((bitrateIndex << 4) | (Array.IndexOf(rates, sampleRate) << 2));
        bytes[3] = (byte)(mono ? 0xC0 : 0x00);
        return bytes;
    }
}
