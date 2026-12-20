using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Media;
using NeuRail.TestKit.Media;

namespace NeuRail.Infrastructure.Tests.Media;

/// <summary>
/// Doodle Video's frame-drawing speed (M13.2 plan §12a) with the installed fonts: a typical slide scene of 10 seconds,
/// drawn at the draft and final formats. A measurement, not a check: it runs only with <c>NEURAIL_DEVSPEED=1</c> and
/// prints its timings (FFmpeg's encoding time comes on top and isn't measured here).
/// </summary>
public sealed class DoodleSpeedTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RenderAsync_TypicalSlide_DraftAndFinalTimings()
    {
        if (Environment.GetEnvironmentVariable("NEURAIL_DEVSPEED") != "1")
        {
            Assert.Skip("A measurement: set NEURAIL_DEVSPEED=1 to run it.");
        }

        var finder = new FontFinder(Microsoft.Extensions.Options.Options.Create(new MediaOptions()), NullLogger<FontFinder>.Instance);
        var renderer = new DoodleFrameRenderer(finder, new FakeVideoEncoder());
        if (await renderer.FontAsync(DoodleStyle.Final with { Font = "Calibri" }, Token) is not { } font)
        {
            Assert.Skip("No TrueType font is installed.");
            return;
        }

        var scene = Scene();
        foreach (var (format, style) in new[] { (VideoFormat.Draft, new DoodleStyle(true, false, "DRAFT") { Font = "Calibri" }), (VideoFormat.Final, DoodleStyle.Final with { Font = "Calibri" }) })
        {
            var watch = Stopwatch.StartNew();
            var (drawn, total) = (0, 0);
            await foreach (var frame in renderer.RenderAsync(scene, format, style, Token))
            {
                drawn++;
                total += frame.RepeatCount;
            }

            watch.Stop();
            Assert.Equal((int)Math.Round(scene.Duration.TotalSeconds * format.Fps), total);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{format.Name} ({font}): {drawn} frames drawn, {total} in the video, {watch.Elapsed.TotalMilliseconds:F0} ms = {watch.Elapsed.TotalMilliseconds / scene.Duration.TotalSeconds:F0} ms per video second");
        }
    }

    private static DoodleStroke Bar(int index)
    {
        var (left, top) = (1000 + (index * 140), 950 - (80 * (index + 2)));
        return new DoodleStroke([new(left, 950), new(left, top), new(left + 100, top), new(left + 100, 950)], 6, index == 3 ? DoodleInk.Accent : DoodleInk.Ink) { Closed = true, Hatch = true };
    }

    // A title, three points and a bar chart, drawn over 7 of 10 seconds, as Doodle Video plans a content slide.
    private static DoodleScene Scene()
    {
        var bars = Enumerable.Range(0, 6).Select(Bar);
        var wave = new DoodleStroke([.. Enumerable.Range(0, 400).Select(index => new DoodlePoint(980 + (index * 2.2), 300 + (Math.Sin(index / 20.0) * 30)))], 5, DoodleInk.Soft);
        return new DoodleScene(
            "scene-03",
            [
                new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(120, 80, 1680, 120)) { Lines = ["Q3 revenue beat the target by twelve percent"], FontSize = 72 },
                new DoodleElement("point1", DoodleElementKind.Text, new DoodleBox(120, 300, 800, 120)) { Lines = ["Integration with the ERP is live"], FontSize = 44 },
                new DoodleElement("point2", DoodleElementKind.Text, new DoodleBox(120, 450, 800, 120)) { Lines = ["Customer portal launched in Ontario"], FontSize = 44 },
                new DoodleElement("point3", DoodleElementKind.Text, new DoodleBox(120, 600, 800, 120)) { Lines = ["Online orders now lead the mix"], FontSize = 44 },
                new DoodleElement("chart1", DoodleElementKind.Path, new DoodleBox(980, 250, 880, 760))
                {
                    Strokes = [new([new(980, 950), new(1860, 950)], 6, DoodleInk.Ink), wave, .. bars],
                    Labels = [.. Enumerable.Range(0, 6).Select(index => new DoodleLabel($"Q{index + 1}", 1050 + (index * 140), 1000, 32) { Anchor = DoodleAnchor.Middle })],
                },
            ],
            [
                new DoodleReveal("title", TimeSpan.Zero, TimeSpan.FromSeconds(1.5)),
                new DoodleReveal("point1", TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(2.5)),
                new DoodleReveal("point2", TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(3.5)),
                new DoodleReveal("point3", TimeSpan.FromSeconds(3.5), TimeSpan.FromSeconds(4.5)),
                new DoodleReveal("chart1", TimeSpan.FromSeconds(4.5), TimeSpan.FromSeconds(7)),
            ],
            TimeSpan.FromSeconds(10));
    }
}
