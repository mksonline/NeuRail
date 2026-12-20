using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Media;
using NeuRail.TestKit.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// Doodle Video's drawing (M13.2b, no package): the rasterizer's anti-aliased non-zero fill, strokes, hatch and
/// pictures; the TrueType reader on a font built in the test; the font finder; and frames from a scene.
/// </summary>
public sealed class DoodleDrawingTests : IDisposable
{
    private static readonly RgbaColor Black = new(0, 0, 0);
    private readonly DirectoryInfo _fonts = Directory.CreateTempSubdirectory("neurail-fonts-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _fonts.Delete(recursive: true);

    [Fact]
    public void Fill_Square_CoversInsideAndBlendsTheEdge()
    {
        var canvas = new DoodleRasterizer(20, 20);

        canvas.Fill([[(2, 2), (10.5, 2), (10.5, 10), (2, 10)]], Black);

        Assert.Equal(0, Pixel(canvas, 5, 5).R);
        Assert.Equal(255, Pixel(canvas, 15, 15).R);
        Assert.InRange(Pixel(canvas, 10, 5).R, 100, 160);
        Assert.Equal(255, Pixel(canvas, 5, 5).A);
    }

    [Fact]
    public void Fill_OverlapAndHole_UsesTheNonZeroRule()
    {
        var canvas = new DoodleRasterizer(30, 30);
        var outer = new[] { (2.0, 2.0), (28.0, 2.0), (28.0, 28.0), (2.0, 28.0) };
        var hole = new[] { (10.0, 10.0), (10.0, 20.0), (20.0, 20.0), (20.0, 10.0) };
        var translucent = new RgbaColor(0, 0, 0, 0.5);

        canvas.Fill([outer, hole], translucent);

        Assert.InRange(Pixel(canvas, 5, 5).R, 125, 130);
        Assert.Equal(255, Pixel(canvas, 15, 15).R);
        var twice = new DoodleRasterizer(30, 30);
        twice.Fill([outer, outer], translucent);
        Assert.InRange(Pixel(twice, 5, 5).R, 125, 130);
    }

    [Fact]
    public void Fill_OutsideOrDegenerate_DrawsNothing()
    {
        var canvas = new DoodleRasterizer(10, 10);

        canvas.Fill([[(20, 20), (30, 20), (30, 30)]], Black);
        canvas.Fill([[(1, 1), (5, 1)], [(double.NaN, 1), (2, 2), (3, 3)]], Black);
        canvas.Fill([], Black);

        Assert.All(Enumerable.Range(0, 100), index => Assert.Equal(255, canvas.Pixels[index * 4]));
    }

    [Fact]
    public void Stroke_Line_HasItsWidthAndRoundEnds()
    {
        var canvas = new DoodleRasterizer(40, 20);

        canvas.Stroke([(10, 10), (30, 10)], 6, Black);

        Assert.Equal(0, Pixel(canvas, 20, 10).R);
        Assert.Equal(0, Pixel(canvas, 20, 12).R);
        Assert.Equal(255, Pixel(canvas, 20, 16).R);
        Assert.True(Pixel(canvas, 8, 10).R < 128);
        Assert.Equal(255, Pixel(canvas, 4, 10).R);
        Assert.Equal(2, DoodleRasterizer.StrokeOutline([(0, 0), (0, 0)], 2, closed: false).Count);
        Assert.Equal(6, DoodleRasterizer.StrokeOutline([(0, 0), (5, 0), (5, 5)], 2, closed: true).Count);
    }

    [Fact]
    public void Fill_Hatch_LeavesStripes()
    {
        var canvas = new DoodleRasterizer(40, 40);

        canvas.Fill([[(0, 0), (40, 0), (40, 40), (0, 40)]], Black, hatch: true);

        var inked = Enumerable.Range(0, 40).Count(x => Pixel(canvas, x, 20).R < 128);
        Assert.InRange(inked, 6, 14);
    }

    [Fact]
    public void DrawPicture_Opacity_BlendsScaledPixels()
    {
        var canvas = new DoodleRasterizer(10, 10);
        var red = new byte[] { 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255 };

        canvas.DrawPicture(red, 2, 2, 0, 0, 5, 5, 1);
        canvas.DrawPicture(red, 2, 2, 5, 5, 5, 5, 0.5);
        canvas.DrawPicture(red, 2, 2, 0, 5, 5, 5, 0);
        canvas.DrawPicture(red, 3, 3, 0, 5, 5, 5, 1);

        Assert.Equal((255, 0, 0), (Pixel(canvas, 2, 2).R, Pixel(canvas, 2, 2).G, Pixel(canvas, 2, 2).B));
        Assert.InRange(Pixel(canvas, 7, 7).G, 126, 129);
        Assert.Equal(255, Pixel(canvas, 2, 7).G);
    }

    [Fact]
    public void Clear_Parse_AndCopy()
    {
        var canvas = new DoodleRasterizer(2, 2);
        var copy = new DoodleRasterizer(2, 2);

        canvas.Clear(RgbaColor.Parse("#102030", RgbaColor.White));
        copy.CopyFrom(canvas);

        Assert.Equal((16, 32, 48), (Pixel(copy, 1, 1).R, Pixel(copy, 1, 1).G, Pixel(copy, 1, 1).B));
        Assert.Equal(RgbaColor.White, RgbaColor.Parse("blue", RgbaColor.White));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DoodleRasterizer(0, 5));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void TryLoad_TinyFont_ReadsMetricsGlyphsAndOutlines(bool format12, bool longLoca)
    {
        var font = TrueTypeFont.TryLoad(TinyFont.Build(format12: format12, longLoca: longLoca))!;

        Assert.Equal(("Tiny Sans", "Regular", 1000, 800, -200), (font.Family, font.Subfamily, font.UnitsPerEm, font.Ascender, font.Descender));
        Assert.Equal((1, 2, 3, 4, 0), (font.Glyph('A'), font.Glyph('O'), font.Glyph('B'), font.Glyph(' '), font.Glyph('Z')));
        Assert.Equal(0, font.Glyph(0x1F600));
        Assert.Equal(600 + 900 + 250, font.Measure("AB "));
        var square = Assert.Single(font.Outline(1));
        Assert.Equal([(0.0, 0.0), (500.0, 0.0), (500.0, 700.0), (0.0, 700.0), (0.0, 0.0)], square);
        var moved = Assert.Single(font.Outline(3));
        Assert.Equal((300.0, 0.0), moved[0]);
        var round = Assert.Single(font.Outline(2));
        Assert.True(round.Count > 12);
        Assert.Equal((100.0, 300.0), round[0]);
        Assert.Empty(font.Outline(4));
        Assert.Empty(font.Outline(99));
        Assert.Equal(0, font.Advance(-1));
    }

    [Fact]
    public void Outline_CompositeOfItselfManyTimes_IsRefusedQuickly()
    {
        var font = TrueTypeFont.TryLoad(TinyFont.Build(bomb: true))!;
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var outline = font.Outline(3);

        Assert.Empty(outline);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.NotEmpty(font.Outline(1));
    }

    [Fact]
    public void TryLoad_NotAFontOrBroken_IsNull()
    {
        var font = TinyFont.Build();
        var truncated = font[..200];
        var otto = (byte[])font.Clone();
        "OTTO"u8.CopyTo(otto);

        Assert.Null(TrueTypeFont.TryLoad("hello world, not a font"u8.ToArray()));
        Assert.Null(TrueTypeFont.TryLoad(truncated));
        Assert.Null(TrueTypeFont.TryLoad(otto));
        Assert.Null(TrueTypeFont.ReadNames(otto));
        Assert.Null(TrueTypeFont.ReadNames(new byte[4]));
        Assert.Equal(("Tiny Sans", "Regular"), TrueTypeFont.ReadNames(font));
    }

    [Fact]
    public void Find_ThemeFontThenFallbackThenAnything()
    {
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny-bold.ttf"), TinyFont.Build(subfamily: "Bold"));
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny.ttf"), TinyFont.Build());
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "other.ttf"), TinyFont.Build("Other Face"));
        File.WriteAllText(Path.Combine(_fonts.FullName, "broken.ttf"), "nope");
        File.WriteAllText(Path.Combine(_fonts.FullName, "readme.txt"), "nope");

        var finder = Finder(_fonts.FullName);

        Assert.Equal(("Tiny Sans", "Regular"), (finder.Find("tiny sans")!.Family, finder.Find("Tiny Sans")!.Subfamily));
        Assert.NotNull(finder.Find("Not Installed"));
        Assert.NotNull(finder.Find(null));
        Assert.Equal(["Other Face", "Tiny Sans", "Tiny Sans"], FontFinder.Index([_fonts.FullName], NullLogger.Instance).Select(font => font.Family));
        Assert.Equal("Bold", FontFinder.Index([_fonts.FullName], NullLogger.Instance)[^1].Subfamily);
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
        var renderer = new DoodleFrameRenderer(Finder(_fonts.FullName), encoder);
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

        var frames = new List<(byte[] Pixels, int Repeat)>();
        await foreach (var frame in renderer.RenderAsync(scene, format, DoodleStyle.Final with { Accent = "#FF0000" }, Token))
        {
            frames.Add((frame.Rgba.ToArray(), frame.RepeatCount));
        }

        Assert.Equal(40, frames.Sum(frame => frame.Repeat));
        Assert.True(frames[^1].Repeat > 10);
        Assert.True(frames.Count < 40);
        var last = frames[^1].Pixels;
        Assert.Contains(Enumerable.Range(0, last.Length / 4), index => last[index * 4] > 200 && last[(index * 4) + 1] < 60);
        Assert.Contains(Enumerable.Range(0, last.Length / 4), index => last[index * 4] < 60 && last[(index * 4) + 1] < 60);
        Assert.Equal((200, 100, 50), (last[((60 * 192) + 150) * 4], last[(((60 * 192) + 150) * 4) + 1], last[(((60 * 192) + 150) * 4) + 2]));
        Assert.Single(encoder.Pictures);
        Assert.Equal("Tiny Sans", await renderer.FontAsync(DoodleStyle.Final with { Font = "Calibri" }, Token));
    }

    [Fact]
    public async Task RenderAsync_CardDraftAndUndecodablePicture_DrawWhatTheyCan()
    {
        File.WriteAllBytes(Path.Combine(_fonts.FullName, "tiny.ttf"), TinyFont.Build());
        var renderer = new DoodleFrameRenderer(Finder(_fonts.FullName), new FailingEncoder());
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
        Assert.Contains(Enumerable.Range(0, only.Pixels.Length / 4), index => only.Pixels[index * 4] > 180 && only.Pixels[(index * 4) + 1] < 80);
        Assert.Equal(10, drawn.Sum(frame => frame.Repeat));
        Assert.Contains(Enumerable.Range(0, drawn[^1].Pixels.Length / 4), index => drawn[^1].Pixels[index * 4] is > 120 and < 235 && Math.Abs(drawn[^1].Pixels[index * 4] - drawn[^1].Pixels[(index * 4) + 2]) < 25);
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

    private static (byte R, byte G, byte B, byte A) Pixel(DoodleRasterizer canvas, int x, int y)
    {
        var offset = ((y * canvas.Width) + x) * 4;
        return (canvas.Pixels[offset], canvas.Pixels[offset + 1], canvas.Pixels[offset + 2], canvas.Pixels[offset + 3]);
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
