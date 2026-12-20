using System.Buffers.Binary;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.Media;

/// <summary>
/// An MP3 encoder for tests (M13.3): writes real, silent constant-bitrate MP3 frames (no tags, no Xing frame) as long as
/// the voice, so the widget's frame reader, joiner and chapter times work on them; records every request.
/// </summary>
public sealed class FakeAudioEncoder : IAudioEncoder
{
    /// <summary>What <see cref="CheckAsync"/> answers.</summary>
    public AudioEncoderStatus Status { get; set; } = new(true, "libmp3lame");

    /// <summary>Each encode, in order.</summary>
    public List<Mp3EncodeRequest> Requests { get; } = [];

    /// <summary>Whether an encode with music fails, as FFmpeg does with music it can't read.</summary>
    public bool RefuseMusic { get; set; }

    /// <inheritdoc />
    public Task<AudioEncoderStatus> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(Status);

    /// <inheritdoc />
    public async Task EncodeMp3Async(Mp3EncodeRequest request, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request);
        if (RefuseMusic && request.Music is not null)
        {
            throw new WidgetException("FFmpeg couldn't read the music.", "Check the music file.");
        }

        var span = request.Audio.Span;
        var duration = span.Length >= 4 && span[..4].SequenceEqual("RIFF"u8) ? WavAudio.Read(request.Audio).Duration : request.Duration;
        await output.WriteAsync(Silence(request.Format, duration), cancellationToken);
    }

    /// <summary>Silent constant-bitrate MP3 frames for a length.</summary>
    /// <param name="format">The format: 44.1 kHz at 128 kbps or 22.05 kHz at 48 kbps, mono or stereo.</param>
    /// <param name="duration">The length.</param>
    /// <returns>The frames.</returns>
    public static byte[] Silence(Mp3Format format, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(format);
        var mpeg1 = format.SampleRate is 44100 or 48000 or 32000;
        var samples = mpeg1 ? 1152 : 576;
        int[] bitrates = mpeg1 ? [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320] : [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
        int[] rates = mpeg1 ? [44100, 48000, 32000] : [22050, 24000, 16000];
        var bitrateIndex = Array.IndexOf(bitrates, format.BitrateKbps);
        var rateIndex = Array.IndexOf(rates, format.SampleRate);
        if (bitrateIndex <= 0 || rateIndex < 0)
        {
            throw new ArgumentException("The fake encoder writes only standard MPEG-1 and MPEG-2 rates.", nameof(format));
        }

        var length = samples / 8 * format.BitrateKbps * 1000 / format.SampleRate;
        var frames = Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds * format.SampleRate / samples));
        var bytes = new byte[frames * length];
        for (var frame = 0; frame < frames; frame++)
        {
            var at = bytes.AsSpan(frame * length);
            BinaryPrimitives.WriteUInt16BigEndian(at, (ushort)(mpeg1 ? 0xFFFB : 0xFFF3));
            at[2] = (byte)((bitrateIndex << 4) | (rateIndex << 2));
            at[3] = (byte)(format.Channels == 1 ? 0xC0 : 0x00);
        }

        return bytes;
    }
}
