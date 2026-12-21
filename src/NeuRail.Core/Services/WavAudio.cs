using System.Buffers.Binary;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Services;

/// <summary>A 16-bit PCM WAV read into memory: its format and its samples' bytes.</summary>
/// <param name="SampleRate">Samples per second.</param>
/// <param name="Channels">The number of channels.</param>
/// <param name="Samples">The PCM bytes, little-endian 16-bit, channels interleaved.</param>
public sealed record WavAudio(int SampleRate, int Channels, ReadOnlyMemory<byte> Samples)
{
    /// <summary>The largest WAV read, in bytes (about 50 minutes of 24 kHz mono).</summary>
    public const int MaxBytes = 160 * 1024 * 1024;

    /// <summary>How long it plays.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples.Length / BytesPerSecond);

    private int BytesPerSecond => SampleRate * Channels * 2;

    /// <summary>Reads a 16-bit PCM WAV: the RIFF header, the <c>fmt </c> chunk and the <c>data</c> chunk; other chunks are skipped.</summary>
    /// <param name="wav">The file's bytes.</param>
    /// <returns>The audio.</returns>
    /// <exception cref="WidgetException">It isn't a 16-bit PCM WAV, or it is too large or cut short.</exception>
    public static WavAudio Read(ReadOnlyMemory<byte> wav)
    {
        var span = wav.Span;
        if (span.Length > MaxBytes)
        {
            throw Bad($"is larger than {MaxBytes / (1024 * 1024)} MB");
        }

        if (span.Length < 12 || !span[..4].SequenceEqual("RIFF"u8) || !span.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw Bad("isn't a WAV file");
        }

        int? rate = null, channels = null;
        var position = 12;
        while (position + 8 <= span.Length)
        {
            var id = span.Slice(position, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(position + 4, 4));
            var body = position + 8;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || body + 16 > span.Length)
                {
                    throw Bad("has a broken format chunk");
                }

                var format = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 2, 2));
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(body + 4, 4));
                var bits = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(body + 14, 2));
                if (format is not (1 or 0xFFFE) || bits != 16 || channels is < 1 or > 2 || rate is < 8000 or > 96000)
                {
                    throw Bad("isn't 16-bit PCM audio in one or two channels");
                }
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (rate is null || channels is null)
                {
                    throw Bad("has its data before its format");
                }

                // Streamed WAVs (FFmpeg to a pipe) write 0 or 0xFFFFFFFF as the data size: take the rest of the file.
                var length = size is 0 or uint.MaxValue || body + (long)size > span.Length ? span.Length - body : (int)size;
                length -= length % (channels.Value * 2);
                return new WavAudio(rate.Value, channels.Value, wav.Slice(body, length));
            }

            position = body + (int)Math.Min(size + (size % 2), int.MaxValue - body);
            if (position < body)
            {
                break;
            }
        }

        throw Bad("has no audio data");
    }

    /// <summary>Joins clips of one format, with silence before each one as given.</summary>
    /// <param name="parts">Each clip with the silence to put before it.</param>
    /// <param name="sampleRate">The format's sample rate, used when <paramref name="parts"/> is empty.</param>
    /// <param name="channels">The format's channels, used when <paramref name="parts"/> is empty.</param>
    /// <param name="trailing">Silence after the last clip.</param>
    /// <returns>The joined audio.</returns>
    /// <exception cref="WidgetException">The clips differ in format, or the result would be too large.</exception>
    public static WavAudio Join(IReadOnlyList<(TimeSpan SilenceBefore, WavAudio Clip)> parts, int sampleRate, int channels, TimeSpan trailing)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count > 0)
        {
            (sampleRate, channels) = (parts[0].Clip.SampleRate, parts[0].Clip.Channels);
        }

        if (parts.Any(part => part.Clip.SampleRate != sampleRate || part.Clip.Channels != channels))
        {
            throw new WidgetException("The voice clips have different audio formats.", "Use one voice source for the whole video.");
        }

        var frame = channels * 2;
        long Bytes(TimeSpan silence) => Math.Max(0, (long)Math.Round(silence.TotalSeconds * sampleRate)) * frame;
        var total = parts.Sum(part => Bytes(part.SilenceBefore) + part.Clip.Samples.Length) + Bytes(trailing);
        if (total > MaxBytes)
        {
            throw new WidgetException("The scene's audio is too long.", "Split long notes across more slides.");
        }

        var buffer = new byte[total];
        long at = 0;
        foreach (var (silence, clip) in parts)
        {
            at += Bytes(silence);
            clip.Samples.Span.CopyTo(buffer.AsSpan((int)at));
            at += clip.Samples.Length;
        }

        return new WavAudio(sampleRate, channels, buffer);
    }

    /// <summary>Silence of a length.</summary>
    /// <param name="length">How long.</param>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="channels">Channels.</param>
    /// <returns>The silence.</returns>
    public static WavAudio Silence(TimeSpan length, int sampleRate, int channels) => Join([], sampleRate, channels, length);

    /// <summary>Writes the audio as a 16-bit PCM WAV file.</summary>
    /// <returns>The file's bytes.</returns>
    public byte[] ToWav()
    {
        var bytes = new byte[44 + Samples.Length];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + Samples.Length));
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)Channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)BytesPerSecond);
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(Channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)Samples.Length);
        Samples.Span.CopyTo(span[44..]);
        return bytes;
    }

    private static WidgetException Bad(string what) =>
        new($"The voice clip {what}.", "Check the voice engine; NeuRail reads 16-bit PCM WAV.");
}
