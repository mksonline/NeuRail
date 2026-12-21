namespace NeuRail.Core.Services;

/// <summary>An MP3's sample rate, channels and constant bit rate.</summary>
/// <param name="SampleRate">Samples per second: 44100 or 22050.</param>
/// <param name="Channels">The number of channels: 1 or 2.</param>
/// <param name="BitrateKbps">The constant bit rate in kilobits per second.</param>
public sealed record Mp3Format(int SampleRate, int Channels, int BitrateKbps)
{
    /// <summary>The final format: 44.1 kHz at 128 kbps (spec "Audio Narration inference rules"), mono for speech.</summary>
    public static Mp3Format Final { get; } = new(44100, 1, 128);

    /// <summary>The draft format: 22.05 kHz mono at 48 kbps (draft and final runs spec §4).</summary>
    public static Mp3Format Draft { get; } = new(22050, 1, 48);

    /// <summary>A short name for artifact qualifiers, such as <c>44k128</c>.</summary>
    public string Name => $"{SampleRate / 1000}k{BitrateKbps}";
}

/// <summary>Audio to encode as one MP3.</summary>
/// <param name="Audio">A 16-bit PCM WAV, or an MP3 (with music, the joined voice).</param>
/// <param name="Format">The MP3's format.</param>
public sealed record Mp3EncodeRequest(ReadOnlyMemory<byte> Audio, Mp3Format Format)
{
    /// <summary>Music to mix under the voice, or null.</summary>
    public VideoMusic? Music { get; init; }

    /// <summary>The audio's length, so music can be trimmed and faded out at its end.</summary>
    public TimeSpan Duration { get; init; }
}

/// <summary>What the audio encoder found on this server.</summary>
/// <param name="Found">Whether FFmpeg was found.</param>
/// <param name="Mp3Encoder">The MP3 encoder it will use, such as <c>libmp3lame</c>; null when none.</param>
public sealed record AudioEncoderStatus(bool Found, string? Mp3Encoder)
{
    /// <summary>Whether it can make MP3s.</summary>
    public bool Ready => Found && Mp3Encoder is not null;
}

/// <summary>
/// Encodes audio (M13.3, Audio Narration): one constant-bit-rate MP3 without tags per chapter, which the widget joins
/// frame by frame and tags itself, or one MP3 with music mixed under the voice. The user-installed FFmpeg does the work
/// in the tool sandbox; widgets never start processes.
/// </summary>
public interface IAudioEncoder
{
    /// <summary>Checks for FFmpeg and an MP3 encoder.</summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>What was found.</returns>
    Task<AudioEncoderStatus> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Encodes a constant-bit-rate MP3 with no ID3 tag and no Xing frame into <paramref name="output"/>.</summary>
    /// <param name="request">The audio, format and music.</param>
    /// <param name="output">Receives the MP3.</param>
    /// <param name="cancellationToken">Cancels the encoding.</param>
    /// <returns>A task that completes when the MP3 is written.</returns>
    Task EncodeMp3Async(Mp3EncodeRequest request, Stream output, CancellationToken cancellationToken);
}
