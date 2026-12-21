using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// A real two-second encode (M13.4c plan §4.5): Skia frames into the installed FFmpeg, through the app's own services
/// and environment detection. It runs only where FFmpeg with an H.264 encoder and a font are installed, and is skipped
/// otherwise, so the suite passes on machines without them.
/// </summary>
public sealed class RealEncodeTests : IAsyncLifetime
{
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task EncodeSegmentAsync_SkiaFramesWithInstalledFfmpeg_WritesAnMp4()
    {
        var encoder = _host.Services.GetRequiredService<IVideoEncoder>();
        var renderer = _host.Services.GetRequiredService<IFrameRenderer>();
        var status = await encoder.CheckAsync(Token);
        if (!status.Found || status.VideoEncoder is null || !status.HasAac)
        {
            Assert.Skip("FFmpeg with an H.264 and the AAC encoder isn't installed.");
        }

        if (await renderer.FontAsync(DoodleStyle.Final, Token) is null)
        {
            Assert.Skip("No font is installed.");
        }

        var format = new VideoFormat(640, 360, 15);
        var scene = new DoodleScene(
            "real",
            [
                new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(160, 120, 1600, 200)) { Lines = ["Revenue grew"], FontSize = 96 },
                new DoodleElement("line", DoodleElementKind.Path, new DoodleBox(0, 0, 1920, 1080)) { Strokes = [new([new(200, 700), new(1700, 500)], 10, DoodleInk.Accent)] },
            ],
            [new DoodleReveal("title", TimeSpan.Zero, TimeSpan.FromSeconds(1)), new DoodleReveal("line", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(0.8))],
            TimeSpan.FromSeconds(2));
        var audio = WavAudio.Silence(TimeSpan.FromSeconds(2), 22050, 1).ToWav();
        using var output = new MemoryStream();
        var started = TimeProvider.System.GetTimestamp();

        await encoder.EncodeSegmentAsync(new VideoSegmentRequest(format, audio, TimeSpan.FromSeconds(2), Draft: true), renderer.RenderAsync(scene, format, DoodleStyle.Final, Token), output, Token);

        var bytes = output.ToArray();
        Assert.True(bytes.Length > 1000, $"The segment has {bytes.Length} bytes.");
        Assert.Equal("ftyp"u8.ToArray(), bytes[4..8]);
        TestContext.Current.SendDiagnosticMessage($"Real 2-second encode with {status.VideoEncoder}: {bytes.Length} bytes in {TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0} ms");
    }
}
