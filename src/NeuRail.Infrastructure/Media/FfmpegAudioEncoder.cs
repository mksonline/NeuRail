using System.Globalization;
using System.Text;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Encodes Audio Narration's MP3s with the server's own FFmpeg (M13.3; user-installed, never bundled): a chapter's WAV
/// voice to constant-bitrate MP3 frames with no tags and no Xing frame, so the widget can join chapters frame by frame
/// without re-encoding (R3.25) and write its own ID3 chapters; and the joined voice with music under it. Arguments are
/// fixed templates with plain file names in the run's own work folder, and every input allows only the file protocol
/// with its demuxer pinned.
/// </summary>
/// <param name="programs">Runs FFmpeg.</param>
public sealed class FfmpegAudioEncoder(MediaPrograms programs) : IAudioEncoder
{
    /// <summary>The MP3 encoders used, best first.</summary>
    public static IReadOnlyList<string> Mp3Encoders { get; } = ["libmp3lame", "libshine", "mp3_mf"];

    /// <summary>The largest MP3 read back.</summary>
    public const long MaxAudioBytes = 512L * 1024 * 1024;

    private static readonly TimeSpan EncodeTimeout = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromMinutes(2);

    private AudioEncoderStatus? _status;

    /// <inheritdoc />
    public async Task<AudioEncoderStatus> CheckAsync(CancellationToken cancellationToken)
    {
        if (_status is { } known)
        {
            return known;
        }

        if (await programs.FindAsync(EnvironmentDetector.Ffmpeg, cancellationToken).ConfigureAwait(false) is null)
        {
            return new AudioEncoderStatus(false, null);
        }

        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", new ProgramStart("ffmpeg", ["-hide_banner", "-encoders"], QuickTimeout, null, null), cancellationToken).ConfigureAwait(false);
        _status = Encoders(Encoding.UTF8.GetString(result.Output));
        return _status;
    }

    /// <summary>Reads FFmpeg's encoder list.</summary>
    /// <param name="list">The output of <c>ffmpeg -encoders</c>.</param>
    /// <returns>The status, with the best MP3 encoder.</returns>
    internal static AudioEncoderStatus Encoders(string list)
    {
        var names = list.Split('\n')
            .Select(line => line.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && parts[0].Length == 6 && parts[0][0] == 'A')
            .Select(parts => parts[1])
            .ToHashSet(StringComparer.Ordinal);
        return new AudioEncoderStatus(true, Mp3Encoders.FirstOrDefault(names.Contains));
    }

    /// <inheritdoc />
    public async Task EncodeMp3Async(Mp3EncodeRequest request, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        var status = await CheckAsync(cancellationToken).ConfigureAwait(false);
        if (!status.Found)
        {
            throw new WidgetException("FFmpeg isn't installed on this server.", EnvironmentDetector.Components.First(item => item.Id == EnvironmentDetector.Ffmpeg).Install);
        }

        if (!status.Ready)
        {
            throw new WidgetException("This server's FFmpeg has no MP3 encoder.", "Install an FFmpeg build with the LAME MP3 encoder (libmp3lame).");
        }

        var voice = VoiceFile(request.Audio.Span);
        var inputs = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal) { ["voice" + voice.Extension] = request.Audio };
        if (request.Music is { } music)
        {
            var (extension, _) = FfmpegVideoEncoder.MusicFormat(music.Content.Span)
                ?? throw new WidgetException("FFmpeg can't read the music: it isn't an MP3, M4A or WAV file.", "Use an MP3, WAV or M4A file.");
            inputs["music" + extension] = music.Content;
        }

        var start = new ProgramStart("ffmpeg", Arguments(request, status.Mp3Encoder!), EncodeTimeout, null, null)
        {
            InputFiles = inputs,
            OutputFiles = ["audio.mp3"],
            MaxOutputFileBytes = MaxAudioBytes,
        };
        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", start, cancellationToken).ConfigureAwait(false);
        if (!result.Files.TryGetValue("audio.mp3", out var bytes) || bytes.Length == 0)
        {
            throw new WidgetException("FFmpeg wrote no audio.", "Check FFmpeg on the Environment page; the server log has its exit code.");
        }

        await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The arguments of an encode: the voice (WAV or MP3), music when there is any (looped, ducked, faded and mixed under
    /// the voice with Doodle Video's filter), to constant-bitrate MP3 at the format's rate and channels, with no ID3 tag
    /// and no Xing frame.
    /// </summary>
    /// <param name="request">The encode.</param>
    /// <param name="encoder">The MP3 encoder.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> Arguments(Mp3EncodeRequest request, string encoder)
    {
        var (extension, demuxer) = VoiceFile(request.Audio.Span);
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-protocol_whitelist", "file", "-f", demuxer, "-i", "voice" + extension,
        };
        if (request.Music is { } music)
        {
            var (musicExtension, musicDemuxer) = FfmpegVideoEncoder.MusicFormat(music.Content.Span)
                ?? throw new WidgetException("FFmpeg can't read the music: it isn't an MP3, M4A or WAV file.", "Use an MP3, WAV or M4A file.");
            arguments.AddRange(["-protocol_whitelist", "file", "-stream_loop", "-1", "-f", musicDemuxer, "-i", "music" + musicExtension]);
            arguments.AddRange(["-filter_complex", FfmpegVideoEncoder.MusicFilter(music, 1, request.Duration), "-map", "[mix]"]);
        }
        else
        {
            arguments.AddRange(["-map", "0:a"]);
        }

        var format = request.Format;
        arguments.AddRange(
        [
            "-c:a", encoder, "-b:a", Number(format.BitrateKbps) + "k", "-ar", Number(format.SampleRate), "-ac", Number(format.Channels),
            "-write_xing", "0", "-id3v2_version", "0", "-write_id3v1", "0",
            "-fs", Number(MaxAudioBytes), "-f", "mp3", "audio.mp3",
        ]);
        return arguments;
    }

    /// <summary>The voice's extension and demuxer from its first bytes: WAV (<c>RIFF</c>/<c>WAVE</c>) or MP3.</summary>
    /// <param name="content">The voice's first bytes.</param>
    /// <returns>The extension and demuxer.</returns>
    internal static (string Extension, string Demuxer) VoiceFile(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WAVE"u8))
        {
            return (".wav", "wav");
        }

        return content.Length >= 2 && content[0] == 0xFF && (content[1] & 0xE0) == 0xE0
            ? (".mp3", "mp3")
            : throw new WidgetException("The voice isn't a WAV or MP3 FFmpeg can encode.", "Check the voice source on the Environment page.");
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
