using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Media;
using NeuRail.TestKit.Media;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// Doodle Video's drawing with SkiaSharp (M13.4c, DEC-099): the font finder on a font built in the test, and frames
/// from a scene (strokes, hatch, letters traced then filled, pictures, the hand, cards and the draft badge).
/// </summary>
public sealed class DoodleDrawingTests : IDisposable
{
    private readonly DirectoryInfo _fonts = Directory.CreateTempSubdirectory("neurail-fonts-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _fonts.Delete(recursive: true);

    [Fact]
    public void Find_ThemeFontThenFallbackThenAnything()
    {
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny-bold.ttf"), TinyFont.Build(subfamily: "Bold"));
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny.ttf"), TinyFont.Build());
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "other.ttf"), TinyFont.Build("Other Face"));
        File.WriteAllText(Path.Combine(_fonts.FullName, "broken.ttf"), "nope");
        File.WriteAllText(Path.Combine(_fonts.FullName, "readme.txt"), "nope");

        var finder = Finder(_fonts.FullName);

        Assert.Equal("Tiny Sans", finder.Find("tiny sans")!.FamilyName);
        Assert.NotNull(finder.Find("Not Installed"));
        Assert.NotNull(finder.Find(null));
        Assert.Equal(["Other Face", "Tiny Sans"], FontFinder.Index([_fonts.FullName], NullLogger.Instance).Select(font => font.Family).Distinct());
        Assert.Equal(3, FontFinder.Index([_fonts.FullName], NullLogger.Instance).Count);
    }

    [Fact]
    public void Find_SystemFonts_NeverPassesASubstituteOffAsTheFamilyAsked()
    {
        var finder = new FontFinder(Microsoft.Extensions.Options.Options.Create(new MediaOptions()), NullLogger<FontFinder>.Instance);

        var found = finder.Find("No Such Family Q7Z");

        // Whatever this machine has installed: a fallback or nothing, but never a font manager's look-alike under that name.
        Assert.NotEqual("No Such Family Q7Z", found?.FamilyName);
        Assert.Same(found, finder.Find("No Such Family Q7Z"));
    }

    [Fact]
    public void Find_NoFonts_IsNull()
    {
        Assert.Null(Finder(_fonts.FullName).Find("Arial"));
        Assert.Empty(FontFinder.Folders(Options(Path.Combine(_fonts.FullName, "missing"))));
        Assert.All(FontFinder.Folders(new MediaOptions()), folder => Assert.True(Directory.Exists(folder)));
    }

    [Fact]
    public async Task RenderAsync_Scene_DrawsItsPartsOverTheirWindowsAndRepeatsStillFrames()
    {
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny.ttf"), TinyFont.Build());
        var encoder = new FakeVideoEncoder();
        var renderer = new SkiaFrameRenderer(Finder(_fonts.FullName), encoder);
        var format = new VideoFormat(192, 108, 10);
        var scene = new DoodleScene(
            "scene-01",
            [
                new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(100, 100, 800, 120)) { Lines = ["ABO AB"], FontSize = 100, TextInk = DoodleInk.Accent },
                new DoodleElement("chart1", DoodleElementKind.Path, new DoodleBox(100, 400, 800, 500))
                {
                    Strokes = [new([new(100, 900), new(900, 900)], 8, DoodleInk.Ink), new([new(200, 500), new(400, 500), new(400, 900), new(200, 900)], 6, DoodleInk.Soft) { Closed = true, Hatch = true }],
                    Labels = [new DoodleLabel("A", 500, 950, 40) { Anchor = DoodleAnchor.Middle }, new DoodleLabel("B", 900, 950, 40) { Anchor = DoodleAnchor.End }],
                },
                new DoodleElement("photo", DoodleElementKind.Image, new DoodleBox(1200, 400, 600, 400)) { Image = new DoodleImage("image/png", new byte[] { 1 }) },
            ],
            [new DoodleReveal("title", TimeSpan.Zero, TimeSpan.FromSeconds(1)), new DoodleReveal("chart1", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2))],
            TimeSpan.FromSeconds(4));

        var frames = await All(renderer.RenderAsync(scene, format, DoodleStyle.Final with { Accent = "#FF0000" }, Token));

        Assert.Equal(40, frames.Sum(frame => frame.Repeat));
        Assert.True(frames[^1].Repeat > 10);
        Assert.True(frames.Count < 40);
        var last = frames[^1].Pixels;
        Assert.Contains(Enumerable.Range(0, last.Length / 4), index => last[index * 4] > 200 && last[(index * 4) + 1] < 60); // the accent title
        Assert.Contains(Enumerable.Range(0, last.Length / 4), index => last[index * 4] < 60 && last[(index * 4) + 1] < 60); // the ink axis
        Assert.Equal((200, 100, 50), (last[((60 * 192) + 150) * 4], last[(((60 * 192) + 150) * 4) + 1], last[(((60 * 192) + 150) * 4) + 2])); // the picture
        Assert.All(Enumerable.Range(0, last.Length / 4), index => Assert.Equal(255, last[(index * 4) + 3]));
        Assert.Single(encoder.Pictures);
        Assert.Equal("Tiny Sans", await renderer.FontAsync(DoodleStyle.Final with { Font = "Calibri" }, Token));
    }

    [Fact]
    public async Task RenderAsync_WhileDrawing_ShowsTheHandAtThePen()
    {
        var renderer = new SkiaFrameRenderer(Finder(_fonts.FullName), new FakeVideoEncoder());
        var format = new VideoFormat(192, 108, 10);
        var scene = new DoodleScene(
            "s",
            [new DoodleElement("line", DoodleElementKind.Path, new DoodleBox(0, 0, 1920, 1080)) { Strokes = [new([new(100, 200), new(1800, 200)], 8, DoodleInk.Ink)] }],
            [new DoodleReveal("line", TimeSpan.Zero, TimeSpan.FromSeconds(1))],
            TimeSpan.FromSeconds(2));

        var frames = await All(renderer.RenderAsync(scene, format, DoodleStyle.Final, Token));

        // The skin of the hand appears in a frame while the line is drawn, and not once it is done.
        static bool Skin(byte[] pixels) => Enumerable.Range(0, pixels.Length / 4).Any(index => pixels[index * 4] is > 225 and < 250 && pixels[(index * 4) + 1] is > 185 and < 215 && pixels[(index * 4) + 2] is > 150 and < 180);
        Assert.Contains(frames.Take(frames.Count - 1), frame => Skin(frame.Pixels));
        Assert.False(Skin(frames[^1].Pixels));
    }

    [Fact]
    public async Task RenderAsync_CardDraftAndUndecodablePicture_DrawWhatTheyCan()
    {
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny.ttf"), TinyFont.Build());
        var renderer = new SkiaFrameRenderer(Finder(_fonts.FullName), new FailingEncoder());
        var format = new VideoFormat(192, 108, 10);
        var draft = new DoodleStyle(true, false, "DRAFT");

        var card = await All(renderer.RenderAsync(new DoodleScene("c", [], [], TimeSpan.FromSeconds(2)) { Card = "3. AB\nnot in this draft" }, format, draft, Token));
        var scene = new DoodleScene(
            "s",
            [new DoodleElement("photo", DoodleElementKind.Image, new DoodleBox(0, 0, 960, 540)) { Image = new DoodleImage("image/png", new byte[] { 1 }) }],
            [new DoodleReveal("photo", TimeSpan.Zero, TimeSpan.FromSeconds(1))],
            TimeSpan.FromSeconds(1));
        var drawn = await All(renderer.RenderAsync(scene, format, draft, Token));

        var only = Assert.Single(card);
        Assert.Equal(20, only.Repeat);
        Assert.Contains(Enumerable.Range(0, only.Pixels.Length / 4), index => only.Pixels[index * 4] > 180 && only.Pixels[(index * 4) + 1] < 80); // the red badge
        Assert.Equal(10, drawn.Sum(frame => frame.Repeat));
        Assert.Contains(Enumerable.Range(0, drawn[^1].Pixels.Length / 4), index => drawn[^1].Pixels[index * 4] is > 120 and < 235 && Math.Abs(drawn[^1].Pixels[index * 4] - drawn[^1].Pixels[(index * 4) + 2]) < 25); // the crossed frame
    }

    [Fact]
    public async Task RenderAsync_NoFont_DrawsTheShapesWithoutLetters()
    {
        var renderer = new SkiaFrameRenderer(Finder(_fonts.FullName), new FakeVideoEncoder());
        var scene = new DoodleScene(
            "s",
            [new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(100, 100, 800, 120)) { Lines = ["Hello"], FontSize = 100 }],
            [],
            TimeSpan.FromSeconds(1));

        var frames = await All(renderer.RenderAsync(scene, new VideoFormat(96, 54, 5), DoodleStyle.Final, Token));

        Assert.Equal(5, frames.Sum(frame => frame.Repeat));
        Assert.All(frames[^1].Pixels, value => Assert.Equal(255, value));
        Assert.Null(await renderer.FontAsync(DoodleStyle.Final, Token));
    }

    [Fact]
    public async Task RenderAsync_Cancelled_Stops()
    {
        var renderer = new SkiaFrameRenderer(Finder(_fonts.FullName), new FakeVideoEncoder());
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => All(renderer.RenderAsync(new DoodleScene("s", [], [], TimeSpan.FromSeconds(1)), new VideoFormat(96, 54, 5), DoodleStyle.Final, cancel.Token)));
    }

    [Fact]
    public void HandSprite_DrawAndDot_PaintNearThePen()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        HandSprite.Draw(canvas, 50, 50, 1, SKColors.Red);
        HandSprite.Dot(canvas, 350, 350, 1, SKColors.Blue);

        var tip = bitmap.GetPixel(60, 51); // inside the pen's tip
        Assert.True(tip.Red > 200 && tip.Green < 80, tip.ToString());
        Assert.True(bitmap.GetPixel(350, 350).Blue > 200 && bitmap.GetPixel(350, 350).Red < 160);
        Assert.Equal(SKColors.White, bitmap.GetPixel(5, 395));
    }

    private static async Task<List<(byte[] Pixels, int Repeat)>> All(IAsyncEnumerable<VideoFrame> frames)
    {
        var list = new List<(byte[] Pixels, int Repeat)>();
        await foreach (var frame in frames)
        {
            list.Add((frame.Rgba.ToArray(), frame.RepeatCount));
        }

        return list;
    }

    private static FontFinder Finder(string folder) => new(Microsoft.Extensions.Options.Options.Create(Options(folder)), NullLogger<FontFinder>.Instance);

    private static MediaOptions Options(string folder)
    {
        var options = new MediaOptions();
        options.FontFolders.Add(folder);
        return options;
    }

    private sealed class FailingEncoder : IVideoEncoder
    {
        public Task<VideoEncoderStatus> CheckAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task EncodeSegmentAsync(VideoSegmentRequest request, IAsyncEnumerable<VideoFrame> frames, Stream output, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task JoinAsync(VideoJoinRequest request, Stream output, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DecodedPicture> DecodePictureAsync(ReadOnlyMemory<byte> picture, int maxWidth, int maxHeight, CancellationToken cancellationToken) =>
            throw new WidgetException("A picture isn't a PNG or JPEG NeuRail can draw.", "Use a PNG.");
    }
}
