using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Widgets.Media.Doodle;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>Doodle Video's render stage without the widget: reveals per beat, HIGHLIGHT marks and the segment key.</summary>
public sealed class DoodleRenderTests
{
    private static readonly DoodleElement Headline = new("title", DoodleElementKind.Text, new DoodleBox(100, 100, 1600, 120))
    {
        Lines = ["Revenue grew twelve percent"],
        FontSize = 60,
    };

    private static readonly DoodleElement Bars = new("chart1", DoodleElementKind.Path, new DoodleBox(100, 300, 800, 600))
    {
        Labels = [new DoodleLabel("12%", 500, 400, 40) { Anchor = DoodleAnchor.Middle }, new DoodleLabel("Q3", 900, 900, 30) { Anchor = DoodleAnchor.End }, new DoodleLabel("Q2", 200, 900, 30)],
    };

    [Fact]
    public void Scene_BeatsAndHighlights_RevealPartsInOrderAndMarkWordsAsSaid()
    {
        var timed = Timed(
            [Beat(["title"], 0, 4, [new TimedEmphasis("twelve percent", 1.5)]), Beat(["title", "chart1"], 4.3, 3, [new TimedEmphasis("12%", 6), new TimedEmphasis("nowhere", 6.5)])],
            8);

        var scene = RenderStage.Scene(timed);

        Assert.Equal(["title", "chart1", "emphasis-1", "emphasis-2"], scene.Reveals.Select(reveal => reveal.Element));
        Assert.Equal((0, 2.8), (scene.Reveals[0].From.TotalSeconds, scene.Reveals[0].To.TotalSeconds));
        Assert.Equal((4.3, 4.3 + 2.1), (scene.Reveals[1].From.TotalSeconds, Math.Round(scene.Reveals[1].To.TotalSeconds, 3)));
        Assert.Equal((1.5, 1.9), (scene.Reveals[2].From.TotalSeconds, Math.Round(scene.Reveals[2].To.TotalSeconds, 3)));
        var underline = Assert.Single(scene.Elements[2].Strokes);
        Assert.Equal((DoodleInk.Accent, 3), (underline.Ink, underline.Points.Count));
        Assert.Equal(100 + (13 * 60 * DoodleShapes.LetterWidth), underline.Points[0].X, 3);
        Assert.True(underline.Points[0].Y > Headline.Baseline(0));
        var circle = Assert.Single(scene.Elements[3].Strokes);
        Assert.Equal(33, circle.Points.Count);
        Assert.InRange(circle.Points.Average(point => point.X), 499, 501);
    }

    [Fact]
    public void Scene_MarkAtTheVeryEndOrNoRoom_IsClampedOrLeftOut()
    {
        var late = RenderStage.Scene(Timed([Beat(["title"], 0, 2, [new TimedEmphasis("Revenue", 2.0)])], 2));
        var none = EmphasisMarks.For(Timed([Beat(["title"], 0, 2, [new TimedEmphasis("Revenue", 1)])], 2), room: 0);

        var reveal = late.Reveals[^1];
        Assert.Equal(2.0, reveal.To.TotalSeconds, 3);
        Assert.True(reveal.From < reveal.To);
        Assert.Empty(none);
    }

    [Theory]
    [InlineData("12%", true)]
    [InlineData("$1.2M", true)]
    [InlineData("4,100", true)]
    [InlineData("−3", true)]
    [InlineData("twelve percent", false)]
    [InlineData("%", false)]
    [InlineData("Q3", false)]
    public void IsNumber_Phrases_CirclesOnlySingleNumbers(string phrase, bool number) => Assert.Equal(number, EmphasisMarks.IsNumber(phrase));

    [Fact]
    public void Find_LinesAndAnchoredLabels_GivesTheBoxUnderThePhrase()
    {
        var elements = new[] { Headline, Bars };

        var q3 = EmphasisMarks.Find(elements, "q3")!;
        var q2 = EmphasisMarks.Find(elements, "Q2")!;

        Assert.Equal((900 - (2 * 30 * DoodleShapes.LetterWidth), 870), (q3.X, q3.Y));
        Assert.Equal((200d, 30d), (q2.X, q2.H));
        Assert.Null(EmphasisMarks.Find(elements, " "));
        Assert.Null(EmphasisMarks.Find(elements, "absent"));
    }

    [Fact]
    public void Key_AnyDrawnOrHeardChange_GivesAnotherSegment()
    {
        var scene = RenderStage.Scene(Timed([Beat(["title"], 0, 2, [])], 2));
        var audio = WavAudio.Silence(TimeSpan.FromSeconds(2), 16000, 1);
        var key = RenderStage.Key(scene, audio, VideoFormat.Draft, DoodleStyle.Final);

        Assert.Equal(key, RenderStage.Key(scene, audio, VideoFormat.Draft, DoodleStyle.Final));
        Assert.NotEqual(key, RenderStage.Key(scene with { Elements = [Headline with { Lines = ["Revenue grew"] }, Bars] }, audio, VideoFormat.Draft, DoodleStyle.Final));
        Assert.NotEqual(key, RenderStage.Key(scene, WavAudio.Silence(TimeSpan.FromSeconds(3), 16000, 1), VideoFormat.Draft, DoodleStyle.Final));
        Assert.NotEqual(key, RenderStage.Key(scene, audio, VideoFormat.Final, DoodleStyle.Final));
        Assert.NotEqual(key, RenderStage.Key(scene, audio, VideoFormat.Draft, DoodleStyle.Final with { Accent = "#000000" }));
        Assert.NotEqual(key, RenderStage.Key(scene, audio, VideoFormat.Draft, DoodleStyle.Final, NeuRail.Core.Data.Sensitivity.Confidential));
    }

    private static TimedBeat Beat(string[] draw, double start, double duration, TimedEmphasis[] emphasis) =>
        new(new BeatPlan(new PlannedBeat(null, "Words."), draw, draw.FirstOrDefault()), new BeatAudio(TimeSpan.FromSeconds(duration), [], null), start, duration, 0, emphasis);

    private static TimedScene Timed(TimedBeat[] beats, double duration)
    {
        var draft = new SceneDraft(new PlannedScene("scene-01", SceneKind.Slide, 1, "Revenue"), [.. beats.Select(beat => beat.Plan)], [Headline, Bars]);
        return new TimedScene(draft, 0, duration, 0, beats);
    }
}
