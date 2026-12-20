using NeuRail.Core.Rendering.Doodle;

namespace NeuRail.Core.Services;

/// <summary>A video's frame size and rate.</summary>
/// <param name="Width">Width in pixels, even.</param>
/// <param name="Height">Height in pixels, even.</param>
/// <param name="Fps">Frames per second.</param>
public sealed record VideoFormat(int Width, int Height, int Fps)
{
    /// <summary>The final format: 1920×1080 at 30 fps (spec "Doodle Video inference rules").</summary>
    public static VideoFormat Final { get; } = new(1920, 1080, 30);

    /// <summary>The draft format: 960×540 at 15 fps (draft and final runs spec §4).</summary>
    public static VideoFormat Draft { get; } = new(960, 540, 15);

    /// <summary>A short name for artifact qualifiers, such as <c>1080p30</c>.</summary>
    public string Name => $"{Height}p{Fps}";

    /// <summary>The bytes of one RGBA frame.</summary>
    public int FrameBytes => Width * Height * 4;
}

/// <summary>One RGBA frame, shown <see cref="RepeatCount"/> times in a row (holds cost one frame).</summary>
/// <param name="Rgba">The pixels, row by row, 4 bytes each; the buffer may be reused once the encoder moved on.</param>
/// <param name="RepeatCount">How many frames it lasts, at least 1.</param>
public sealed record VideoFrame(ReadOnlyMemory<byte> Rgba, int RepeatCount);

/// <summary>A picture decoded to RGBA.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Rgba">The pixels.</param>
public sealed record DecodedPicture(int Width, int Height, ReadOnlyMemory<byte> Rgba);

/// <summary>What the encoder found on this server.</summary>
/// <param name="Found">Whether FFmpeg was found.</param>
/// <param name="VideoEncoder">The H.264 encoder it will use, such as <c>libx264</c>; null when none.</param>
/// <param name="HasAac">Whether it has an AAC encoder.</param>
public sealed record VideoEncoderStatus(bool Found, string? VideoEncoder, bool HasAac)
{
    /// <summary>Whether it can make the videos (H.264 and AAC).</summary>
    public bool Ready => Found && VideoEncoder is not null && HasAac;
}

/// <summary>One scene's segment to encode.</summary>
/// <param name="Format">The frame size and rate; every segment of one video has the same.</param>
/// <param name="Audio">The scene's voice as one 16-bit PCM WAV, exactly <paramref name="Duration"/> long.</param>
/// <param name="Duration">The scene's length.</param>
/// <param name="Draft">Whether it is a draft (faster, lower quality settings).</param>
public sealed record VideoSegmentRequest(VideoFormat Format, ReadOnlyMemory<byte> Audio, TimeSpan Duration, bool Draft);

/// <summary>Music under a video's voice.</summary>
/// <param name="Content">The music file's bytes.</param>
/// <param name="Extension">Its extension: <c>.mp3</c>, <c>.wav</c> or <c>.m4a</c>.</param>
/// <param name="DuckDb">How far it drops under the voice, in dB (negative, such as -18).</param>
/// <param name="Muted">Time ranges with no music (No music).</param>
public sealed record VideoMusic(ReadOnlyMemory<byte> Content, string Extension, double DuckDb, IReadOnlyList<(TimeSpan From, TimeSpan To)> Muted);

/// <summary>Segments to join into one video without re-encoding its pictures (R3.25).</summary>
/// <param name="Segments">The segments' bytes, in order.</param>
/// <param name="Music">Music to mix under the voice, or null.</param>
/// <param name="CaptionsSrt">Captions as SRT for a soft subtitle track, or null.</param>
public sealed record VideoJoinRequest(IReadOnlyList<ReadOnlyMemory<byte>> Segments, VideoMusic? Music, string? CaptionsSrt)
{
    /// <summary>The joined video's length, so music can be trimmed and faded out at its end.</summary>
    public TimeSpan Duration { get; init; }
}

/// <summary>
/// Encodes videos (iteration doc §6, M13.2): one MP4 segment per scene from frames and the scene's audio, then a join that
/// copies the segments' pictures and only re-encodes audio when music is mixed. The user-installed FFmpeg does the work
/// in the tool sandbox; widgets never start processes.
/// </summary>
public interface IVideoEncoder
{
    /// <summary>Checks for FFmpeg and its H.264 and AAC encoders.</summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>What was found.</returns>
    Task<VideoEncoderStatus> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Encodes one segment (H.264 <c>yuv420p</c>, AAC 48 kHz) into <paramref name="output"/>.</summary>
    /// <param name="request">The format and audio.</param>
    /// <param name="frames">The frames, in order; their repeat counts add up to the duration.</param>
    /// <param name="output">Receives the MP4.</param>
    /// <param name="cancellationToken">Cancels the encoding.</param>
    /// <returns>A task that completes when the segment is written.</returns>
    Task EncodeSegmentAsync(VideoSegmentRequest request, IAsyncEnumerable<VideoFrame> frames, Stream output, CancellationToken cancellationToken);

    /// <summary>Joins segments into one MP4, with music and a subtitle track when given.</summary>
    /// <param name="request">The segments, music and captions.</param>
    /// <param name="output">Receives the MP4.</param>
    /// <param name="cancellationToken">Cancels the join.</param>
    /// <returns>A task that completes when the video is written.</returns>
    Task JoinAsync(VideoJoinRequest request, Stream output, CancellationToken cancellationToken);

    /// <summary>Decodes a PNG or JPEG picture to RGBA, scaled down to fit a box when larger.</summary>
    /// <param name="picture">The picture's bytes.</param>
    /// <param name="maxWidth">The box's width.</param>
    /// <param name="maxHeight">The box's height.</param>
    /// <param name="cancellationToken">Cancels the decoding.</param>
    /// <returns>The pixels.</returns>
    Task<DecodedPicture> DecodePictureAsync(ReadOnlyMemory<byte> picture, int maxWidth, int maxHeight, CancellationToken cancellationToken);
}

/// <summary>Draws a planned doodle scene as frames (M13.2 plan §3 C3): text from installed fonts, strokes revealed over time, a hand following the pen.</summary>
public interface IFrameRenderer
{
    /// <summary>The font text will be lettered with: the style's font when installed, else a common one (FCH8310 when none).</summary>
    /// <param name="style">The style, with the theme's font.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The font's family name, or <see langword="null"/> when no font is installed.</returns>
    Task<string?> FontAsync(DoodleStyle style, CancellationToken cancellationToken);

    /// <summary>The frames of a scene, in order, their repeat counts adding up to its duration.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="format">The frame size and rate.</param>
    /// <param name="style">Draft or final looks.</param>
    /// <param name="cancellationToken">Cancels the drawing.</param>
    /// <returns>The frames.</returns>
    /// <remarks>A frame's pixels may be reused for the next one: write or copy them before asking for it.</remarks>
    IAsyncEnumerable<VideoFrame> RenderAsync(DoodleScene scene, VideoFormat format, DoodleStyle style, CancellationToken cancellationToken);
}
