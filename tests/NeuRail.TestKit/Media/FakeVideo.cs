using System.Runtime.CompilerServices;
using System.Text;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.Media;

/// <summary>
/// A video encoder for tests (M13.2b): counts the frames of each segment, writes a small stand-in file per segment and
/// per join (<c>segment:&lt;n&gt;</c>, then the segments joined by <c>|</c>), and records every request.
/// </summary>
public sealed class FakeVideoEncoder : IVideoEncoder
{
    /// <summary>What <see cref="CheckAsync"/> answers.</summary>
    public VideoEncoderStatus Status { get; set; } = new(true, "libx264", true);

    /// <summary>Each segment encoded: its request and how many frames it had (repeats counted).</summary>
    public List<(VideoSegmentRequest Request, int Frames)> Segments { get; } = [];

    /// <summary>Each join.</summary>
    public List<VideoJoinRequest> Joins { get; } = [];

    /// <summary>Whether a join with music fails, as FFmpeg does with music it can't read.</summary>
    public bool RefuseMusic { get; set; }

    /// <summary>Each picture decoded: its box.</summary>
    public List<(int MaxWidth, int MaxHeight)> Pictures { get; } = [];

    /// <inheritdoc />
    public Task<VideoEncoderStatus> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(Status);

    /// <inheritdoc />
    public async Task EncodeSegmentAsync(VideoSegmentRequest request, IAsyncEnumerable<VideoFrame> frames, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        var count = 0;
        await foreach (var frame in frames.WithCancellation(cancellationToken))
        {
            count += frame.RepeatCount;
        }

        Segments.Add((request, count));
        await output.WriteAsync(Encoding.UTF8.GetBytes($"segment:{Segments.Count}"), cancellationToken);
    }

    /// <inheritdoc />
    public async Task JoinAsync(VideoJoinRequest request, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        Joins.Add(request);
        if (RefuseMusic && request.Music is not null)
        {
            throw new WidgetException("FFmpeg couldn't join the video's segments.", "Check the music file.");
        }

        await output.WriteAsync(Encoding.UTF8.GetBytes(string.Join('|', request.Segments.Select(segment => Encoding.UTF8.GetString(segment.Span)))), cancellationToken);
    }

    /// <inheritdoc />
    public Task<DecodedPicture> DecodePictureAsync(ReadOnlyMemory<byte> picture, int maxWidth, int maxHeight, CancellationToken cancellationToken)
    {
        Pictures.Add((maxWidth, maxHeight));
        return Task.FromResult(new DecodedPicture(1, 1, new byte[] { 200, 100, 50, 255 }));
    }
}

/// <summary>A frame renderer for tests: one blank frame repeated for the scene's length, and a fixed font answer.</summary>
public sealed class FakeFrameRenderer : IFrameRenderer
{
    private readonly Dictionary<VideoFormat, byte[]> _blank = [];

    /// <summary>The font <see cref="FontAsync"/> reports, or null for none installed.</summary>
    public string? Font { get; set; } = "Calibri";

    /// <summary>Each scene rendered, with its style.</summary>
    public List<(DoodleScene Scene, DoodleStyle Style)> Scenes { get; } = [];

    /// <inheritdoc />
    public Task<string?> FontAsync(DoodleStyle style, CancellationToken cancellationToken) => Task.FromResult(Font);

    /// <inheritdoc />
    public async IAsyncEnumerable<VideoFrame> RenderAsync(DoodleScene scene, VideoFormat format, DoodleStyle style, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(format);
        Scenes.Add((scene, style));
        if (!_blank.TryGetValue(format, out var blank))
        {
            blank = new byte[format.FrameBytes];
            _blank[format] = blank;
        }

        await Task.Yield();
        yield return new VideoFrame(blank, Math.Max(1, (int)Math.Round(scene.Duration.TotalSeconds * format.Fps)));
    }
}
