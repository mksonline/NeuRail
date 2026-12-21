using System.Globalization;
using System.Text;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Infrastructure.Tools;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Encodes Doodle Video with the server's own FFmpeg (M13.2b; user-installed, never bundled, Q8): one H.264/AAC segment
/// per scene from raw RGBA frames on standard input and the scene's voice, the segments joined with <c>-c:v copy</c>
/// (with music and a soft subtitle track when asked), and pictures decoded to RGBA. Arguments are fixed templates with
/// plain file names in the run's own work folder, and every input allows only the file and pipe protocols.
/// </summary>
/// <param name="programs">Runs FFmpeg.</param>
public sealed class FfmpegVideoEncoder(MediaPrograms programs) : IVideoEncoder
{
    /// <summary>The H.264 encoders used, best first.</summary>
    public static IReadOnlyList<string> H264Encoders { get; } = ["libx264", "libopenh264", "h264_videotoolbox", "h264_mf"];

    /// <summary>The largest picture decoded, per side.</summary>
    public const int MaxPictureSide = 16384;

    /// <summary>The most pixels of a picture decoded.</summary>
    public const long MaxPicturePixels = 64L * 1024 * 1024;

    /// <summary>The largest encoded file read back.</summary>
    public const long MaxVideoBytes = 1L << 30;

    private static readonly TimeSpan EncodeTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromMinutes(2);

    private VideoEncoderStatus? _status;

    /// <inheritdoc />
    public async Task<VideoEncoderStatus> CheckAsync(CancellationToken cancellationToken)
    {
        if (_status is { } known)
        {
            return known;
        }

        if (await programs.FindAsync(EnvironmentDetector.Ffmpeg, cancellationToken).ConfigureAwait(false) is null)
        {
            return new VideoEncoderStatus(false, null, false);
        }

        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", new ProgramStart("ffmpeg", ["-hide_banner", "-encoders"], QuickTimeout, null, null), cancellationToken).ConfigureAwait(false);
        _status = Encoders(Encoding.UTF8.GetString(result.Output));
        return _status;
    }

    /// <summary>Reads FFmpeg's encoder list.</summary>
    /// <param name="list">The output of <c>ffmpeg -encoders</c>.</param>
    /// <returns>The status, with the best H.264 encoder and whether AAC is there.</returns>
    internal static VideoEncoderStatus Encoders(string list)
    {
        var names = list.Split('\n')
            .Select(line => line.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2 && parts[0].Length == 6)
            .Select(parts => parts[1])
            .ToHashSet(StringComparer.Ordinal);
        return new VideoEncoderStatus(true, H264Encoders.FirstOrDefault(names.Contains), names.Contains("aac"));
    }

    /// <inheritdoc />
    public async Task EncodeSegmentAsync(VideoSegmentRequest request, IAsyncEnumerable<VideoFrame> frames, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        var encoder = await EncoderAsync(cancellationToken).ConfigureAwait(false);
        var start = new ProgramStart("ffmpeg", SegmentArguments(request, encoder), EncodeTimeout, null, null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { ["voice.wav"] = request.Audio },
            OutputFiles = ["segment.mp4"],
            MaxOutputFileBytes = MaxVideoBytes,
            WriteInput = async (stdin, token) =>
            {
                await foreach (var frame in frames.WithCancellation(token).ConfigureAwait(false))
                {
                    if (frame.Rgba.Length != request.Format.FrameBytes)
                    {
                        throw new InvalidDataException("A frame isn't the size of the video.");
                    }

                    for (var repeat = 0; repeat < frame.RepeatCount; repeat++)
                    {
                        await stdin.WriteAsync(frame.Rgba, token).ConfigureAwait(false);
                    }
                }
            },
        };
        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", start, cancellationToken).ConfigureAwait(false);
        await WriteAsync(result, "segment.mp4", output, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The arguments of a segment: raw frames on standard input, the voice from a file, padded to the scene.</summary>
    /// <param name="request">The segment.</param>
    /// <param name="encoder">The H.264 encoder.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> SegmentArguments(VideoSegmentRequest request, string encoder)
    {
        var format = request.Format;
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-protocol_whitelist", "pipe", "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{format.Width}x{format.Height}", "-framerate", Number(format.Fps), "-i", "pipe:0",
            "-protocol_whitelist", "file", "-i", "voice.wav",
            "-map", "0:v", "-map", "1:a",
            "-c:v", encoder,
        };
        arguments.AddRange(encoder switch
        {
            "libx264" => ["-preset", request.Draft ? "ultrafast" : "veryfast", "-crf", request.Draft ? "28" : "20"],
            _ => ["-b:v", request.Draft ? "1M" : "6M"],
        });
        arguments.AddRange(
        [
            "-pix_fmt", "yuv420p", "-r", Number(format.Fps), "-g", Number(format.Fps * 2),
            "-c:a", "aac", "-b:a", "160k", "-ar", "48000", "-ac", "2", "-af", "apad",
            "-t", Number(Math.Round(request.Duration.TotalSeconds, 3)),
            "-movflags", "+faststart", "-fs", Number(MaxVideoBytes), "-f", "mp4", "segment.mp4",
        ]);
        return arguments;
    }

    /// <inheritdoc />
    public async Task JoinAsync(VideoJoinRequest request, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        if (request.Segments.Count == 0)
        {
            throw new WidgetException("There are no scenes to join.", "Check that the deck has slides and that not every slide is skipped.");
        }

        await EncoderAsync(cancellationToken).ConfigureAwait(false);
        var inputs = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        var list = new StringBuilder();
        for (var index = 0; index < request.Segments.Count; index++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"segment-{index + 1:0000}.mp4");
            inputs[name] = request.Segments[index];
            list.Append("file '").Append(name).Append("'\n");
        }

        inputs["list.txt"] = Encoding.UTF8.GetBytes(list.ToString());
        if (request.Music is { } music)
        {
            inputs["music" + MusicFile(music).Extension] = music.Content;
        }

        if (request.CaptionsSrt is { } captions)
        {
            inputs["captions.srt"] = Encoding.UTF8.GetBytes(captions);
        }

        var start = new ProgramStart("ffmpeg", JoinArguments(request), EncodeTimeout, null, null)
        {
            InputFiles = inputs,
            OutputFiles = ["video.mp4"],
            MaxOutputFileBytes = MaxVideoBytes,
        };
        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", start, cancellationToken).ConfigureAwait(false);
        await WriteAsync(result, "video.mp4", output, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The arguments of the join: the segments through the concat demuxer with the video copied; music, when there is
    /// any, looped, lowered by its duck level, muted where asked, faded in and out over 2 s and mixed under the voice
    /// (the audio is re-encoded, the video never); captions as a soft <c>mov_text</c> track.
    /// </summary>
    /// <param name="request">The join.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> JoinArguments(VideoJoinRequest request)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-protocol_whitelist", "file", "-f", "concat", "-safe", "1", "-i", "list.txt",
        };
        var next = 1;
        int? musicInput = null, captionsInput = null;
        if (request.Music is { } music)
        {
            var (extension, demuxer) = MusicFile(music);
            arguments.AddRange(["-protocol_whitelist", "file", "-stream_loop", "-1", "-f", demuxer, "-i", "music" + extension]);
            musicInput = next++;
        }

        if (request.CaptionsSrt is not null)
        {
            arguments.AddRange(["-protocol_whitelist", "file", "-i", "captions.srt"]);
            captionsInput = next;
        }

        arguments.AddRange(["-map", "0:v", "-c:v", "copy"]);
        if (musicInput is { } input)
        {
            arguments.AddRange(["-filter_complex", MusicFilter(request.Music!, input, request.Duration), "-map", "[mix]", "-c:a", "aac", "-b:a", "160k", "-ar", "48000"]);
        }
        else
        {
            arguments.AddRange(["-map", "0:a", "-c:a", "copy"]);
        }

        if (captionsInput is { } subtitles)
        {
            arguments.AddRange(["-map", Number(subtitles) + ":s", "-c:s", "mov_text"]);
        }

        arguments.AddRange(["-movflags", "+faststart", "-fs", Number(MaxVideoBytes), "-f", "mp4", "video.mp4"]);
        return arguments;
    }

    /// <summary>The music's filter graph: duck level, muted spans, fades, mixed under the voice for the video's length.</summary>
    /// <param name="music">The music.</param>
    /// <param name="input">Its input number.</param>
    /// <param name="duration">The video's length.</param>
    /// <returns>The graph, ending in <c>[mix]</c>.</returns>
    internal static string MusicFilter(VideoMusic music, int input, TimeSpan duration)
    {
        var seconds = Math.Max(0, duration.TotalSeconds);
        var fadeOut = Math.Max(0, seconds - 2);
        var graph = new StringBuilder();
        graph.Append(CultureInfo.InvariantCulture, $"[{input}:a]aformat=sample_rates=48000:channel_layouts=stereo,volume={Number(music.DuckDb)}dB");
        if (music.Muted.Count > 0)
        {
            var spans = string.Join('+', music.Muted.Select(span => $"between(t\\,{Number(span.From.TotalSeconds)}\\,{Number(span.To.TotalSeconds)})"));
            graph.Append(CultureInfo.InvariantCulture, $",volume=0:enable='{spans}'");
        }

        graph.Append(CultureInfo.InvariantCulture, $",afade=t=in:st=0:d=2,afade=t=out:st={Number(fadeOut)}:d=2,atrim=0:{Number(seconds)}[music];");
        graph.Append("[0:a][music]amix=inputs=2:duration=first:normalize=0[mix]");
        return graph.ToString();
    }

    /// <inheritdoc />
    public async Task<DecodedPicture> DecodePictureAsync(ReadOnlyMemory<byte> picture, int maxWidth, int maxHeight, CancellationToken cancellationToken)
    {
        var size = PictureHeader.Size(picture.Span);
        if (size is not { } found || found.Width < 1 || found.Height < 1 || found.Width > MaxPictureSide || found.Height > MaxPictureSide || (long)found.Width * found.Height > MaxPicturePixels)
        {
            throw new WidgetException("A picture isn't a PNG or JPEG NeuRail can draw.", "Use a PNG or JPEG of at most 16,384 pixels a side.");
        }

        var (width, height) = Fit(found.Width, found.Height, Math.Max(1, maxWidth), Math.Max(1, maxHeight));
        var name = PictureHeader.IsPng(picture.Span) ? "picture.png" : "picture.jpg";
        var start = new ProgramStart("ffmpeg", DecodeArguments(name, width, height), QuickTimeout, null, null)
        {
            InputFiles = new Dictionary<string, ReadOnlyMemory<byte>> { [name] = picture },
            OutputFiles = ["picture.rgba"],
            MaxOutputFileBytes = (long)width * height * 4,
        };
        var result = await programs.RunAsync(EnvironmentDetector.Ffmpeg, "FFmpeg", start, cancellationToken).ConfigureAwait(false);
        if (!result.Files.TryGetValue("picture.rgba", out var rgba) || rgba.Length != width * height * 4)
        {
            throw new WidgetException("FFmpeg couldn't read a picture.", "Check that the picture opens in an image viewer.");
        }

        return new DecodedPicture(width, height, rgba);
    }

    /// <summary>The arguments of a picture decode: one frame, scaled, as raw RGBA.</summary>
    /// <param name="name">The picture's file name.</param>
    /// <param name="width">The width to scale to.</param>
    /// <param name="height">The height.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> DecodeArguments(string name, int width, int height) =>
    [
        "-hide_banner", "-loglevel", "error", "-y",
        "-protocol_whitelist", "file", "-i", name,
        "-frames:v", "1", "-vf", $"scale={width}:{height}:flags=area", "-fs", Number((long)width * height * 4), "-f", "rawvideo", "-pix_fmt", "rgba", "picture.rgba",
    ];

    /// <summary>A picture's size scaled down to fit a box, keeping its shape; never scaled up.</summary>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="maxWidth">The box's width.</param>
    /// <param name="maxHeight">The box's height.</param>
    /// <returns>The size.</returns>
    internal static (int Width, int Height) Fit(int width, int height, int maxWidth, int maxHeight)
    {
        var scale = Math.Min(1, Math.Min(maxWidth / (double)width, maxHeight / (double)height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>
    /// The music's file name extension and FFmpeg demuxer, from its first bytes rather than its name: an MP3 (ID3 tag or
    /// frame sync), an MPEG-4 audio file (<c>ftyp</c>) or a WAV (<c>RIFF</c>/<c>WAVE</c>). Pinning the demuxer keeps a
    /// playlist or manifest disguised as music from making FFmpeg open other files.
    /// </summary>
    /// <param name="content">The music's first bytes.</param>
    /// <returns>The extension and demuxer, or <see langword="null"/> for anything else.</returns>
    internal static (string Extension, string Demuxer)? MusicFormat(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 3 && content[..3].SequenceEqual("ID3"u8))
        {
            return (".mp3", "mp3");
        }

        if (content.Length >= 2 && content[0] == 0xFF && (content[1] & 0xE0) == 0xE0)
        {
            return (".mp3", "mp3");
        }

        if (content.Length >= 8 && content[4..8].SequenceEqual("ftyp"u8))
        {
            return (".m4a", "mov");
        }

        return content.Length >= 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WAVE"u8) ? (".wav", "wav") : null;
    }

    private static (string Extension, string Demuxer) MusicFile(VideoMusic music) =>
        MusicFormat(music.Content.Span) ?? throw new WidgetException("FFmpeg can't read the music: it isn't an MP3, M4A or WAV file.", "Use an MP3, WAV or M4A file.");

    private async Task<string> EncoderAsync(CancellationToken cancellationToken)
    {
        var status = await CheckAsync(cancellationToken).ConfigureAwait(false);
        if (!status.Found)
        {
            throw new WidgetException("FFmpeg isn't installed on this server.", EnvironmentDetector.Components.First(item => item.Id == EnvironmentDetector.Ffmpeg).Install);
        }

        if (!status.Ready)
        {
            throw new WidgetException("This server's FFmpeg has no H.264 or no AAC encoder.", "Install an FFmpeg build with libx264 (or OpenH264) and AAC.");
        }

        return status.VideoEncoder!;
    }

    private static async Task WriteAsync(ProgramResult result, string name, Stream output, CancellationToken cancellationToken)
    {
        if (!result.Files.TryGetValue(name, out var bytes) || bytes.Length == 0)
        {
            throw new WidgetException("FFmpeg wrote no video.", "Check FFmpeg on the Environment page; the server log has its exit code.");
        }

        await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
