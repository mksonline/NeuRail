using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Media.Doodle;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Doodle Video's timing, captions and render plan (M13.2 plan §5 "Timing", "Target length", "Captions", §12 D1), and
/// the Preview plan's scene strip and script.
/// </summary>
public sealed class DoodleTimingTests
{
    [Fact]
    public void Lay_Beats_FollowTheTimingRules()
    {
        var scenes = new[]
        {
            Draft("scene-01", ["One two three four five.", "Six seven eight."]),
            Draft("scene-02", [string.Empty], new SpecialInstructions { PauseAfter = true, HoldSeconds = 2 }),
        };

        var timed = TimingPlanner.Lay(scenes, (draft, index) => TimingPlanner.Estimated(draft.Beats[index].Beat.Spoken));

        var first = timed[0];
        Assert.Equal((0.0, 2.0, 1.4), (first.Beats[0].StartSec, first.Beats[0].DurationSec, first.Beats[0].DrawSec));
        Assert.Equal((2.3, 1.2, 0.3), (first.Beats[1].StartSec, first.Beats[1].DurationSec, first.Beats[1].SilenceBeforeSec));
        Assert.Equal((0.8, 4.3), (first.HoldSec, first.DurationSec));
        var second = timed[1];
        Assert.Equal((4.3, TimingPlanner.SilentBeat, 2.0 + 0.8 + 1 + 2), (second.StartSec, second.Beats[0].DurationSec, second.DurationSec));
        Assert.Equal(4.3 + 5.8, TimingPlanner.Length(timed));
        Assert.Equal(0, TimingPlanner.Length([]));
    }

    [Fact]
    public void Lay_Highlight_IsTimedByTheWordThatStartsIt()
    {
        var draft = Draft("scene-03", ["Revenue grew.", "Q3 is twelve percent above target."]) with { };
        draft = draft with { Scene = draft.Scene with { Highlight = "target; missing" }, Beats = [draft.Beats[0], draft.Beats[1] with { Beat = draft.Beats[1].Beat with { Highlight = ["twelve percent"] } }] };

        var timed = TimingPlanner.Lay([draft], (d, index) => TimingPlanner.Estimated(d.Beats[index].Beat.Spoken));

        var beat = timed[0].Beats[1];
        Assert.Equal(["twelve percent", "target"], beat.Emphasis.Select(emphasis => emphasis.Text));
        Assert.True(beat.Emphasis[0].AtSec > beat.StartSec && beat.Emphasis[1].AtSec > beat.Emphasis[0].AtSec);
        Assert.Empty(timed[0].Beats[0].Emphasis);
    }

    [Fact]
    public void ChooseRate_Target_StaysWithinTenPercent()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 150));
        var scenes = new[] { Draft("scene-01", [words]), Draft("scene-02", [string.Empty], new SpecialInstructions { SlowDown = true }) };

        Assert.Equal(1, TimingPlanner.ChooseRate(scenes, null));
        Assert.Equal(TimingPlanner.MaxRate, TimingPlanner.ChooseRate(scenes, 30));
        Assert.Equal(TimingPlanner.MinRate, TimingPlanner.ChooseRate(scenes, 120));
        Assert.Equal(1, TimingPlanner.ChooseRate(scenes, 63.6));
        Assert.Equal(TimingPlanner.MaxRate, TimingPlanner.ChooseRate(scenes, 1));
        Assert.Equal(1, TimingPlanner.ChooseRate([Draft("scene-01", [string.Empty])], 60));
        Assert.Equal(0.9, TimingPlanner.SceneRate(scenes[1].Scene, 1));
        Assert.Equal(0.99, TimingPlanner.SceneRate(scenes[1].Scene, 1.1));
    }

    [Theory]
    [InlineData(100, null, false)]
    [InlineData(104, 100.0, false)]
    [InlineData(106, 100.0, true)]
    [InlineData(94, 100.0, true)]
    public void Missed_Length_ComparesWithFivePercent(double length, double? target, bool missed) => Assert.Equal(missed, TimingPlanner.Missed(length, target));

    [Fact]
    public void Estimate_Text_IsAtOneHundredFiftyWordsAMinute()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), TimingPlanner.Estimate("one two three four five"));
        Assert.Equal(TimeSpan.FromSeconds(2.5), TimingPlanner.Estimate("one two three four five", 0.8));
        Assert.Equal(TimeSpan.Zero, TimingPlanner.Estimate(string.Empty));
        Assert.Empty(TimingPlanner.Estimated(string.Empty).Words);
    }

    [Fact]
    public void Captions_LongBeat_SplitsAtWordsIntoTwoLinesOfFortyTwoAndNeverPassesTheBeat()
    {
        var text = string.Join(' ', Enumerable.Range(1, 40).Select(number => $"word{number}"));
        var draft = Draft("scene-01", [text, "Short one."]);
        var timed = TimingPlanner.Lay([draft], (d, index) => TimingPlanner.Estimated(d.Beats[index].Beat.Spoken));

        var captions = CaptionWriter.Captions(timed);

        Assert.True(captions.Count >= 4);
        Assert.All(captions, caption => Assert.True(caption.Lines.Count <= 2 && caption.Lines.All(line => line.Length <= CaptionWriter.LineLength)));
        var beatEnd = timed[0].Beats[0].StartSec + timed[0].Beats[0].DurationSec;
        var last = captions.Last(caption => caption.Lines.Any(line => line.Contains("word40", StringComparison.Ordinal)));
        Assert.Equal(beatEnd, last.EndSec);
        Assert.Equal(["Short one"], captions[^1].Lines);
        Assert.True(captions[^1].StartSec >= beatEnd);
        for (var index = 1; index < captions.Count; index++)
        {
            Assert.True(captions[index].StartSec >= captions[index - 1].StartSec);
        }
    }

    [Fact]
    public void Beat_LongWordOrNoWords_IsCutOrEmpty()
    {
        var word = new string('x', 60);
        var captions = CaptionWriter.Beat(word, WordTimings.Estimate(word, TimeSpan.FromSeconds(1)), 10, 1);

        Assert.Equal(CaptionWriter.LineLength, Assert.Single(Assert.Single(captions).Lines).Length);
        Assert.Empty(CaptionWriter.Beat("Hi", [], 0, 1));
    }

    [Fact]
    public void Srt_Captions_WritesNumberedCuesWithClockTimes()
    {
        var srt = CaptionWriter.Srt([new Caption(1.5, 3.25, ["Hello there", "General --> Kenobi"]), new Caption(3725.001, 3726, ["Bye"])]);

        Assert.Equal("1\n00:00:01,500 --> 00:00:03,250\nHello there\nGeneral -> Kenobi\n\n2\n01:02:05,001 --> 01:02:06,000\nBye\n\n", srt);
        Assert.Equal("00:00:00,000", CaptionWriter.Clock(-2));
    }

    [Fact]
    public void Read_SpecExample_RoundTrips()
    {
        const string json = """
            {
              "scenes": [{
                "slide": 3,
                "beats": [
                  { "draw": "chart1", "audio": "audio/s03-b1.mp3", "startSec": 41.2, "durationSec": 3.8 },
                  { "draw": "chart1>Q3", "emphasis": ["twelve percent"], "audio": "audio/s03-b2.mp3", "startSec": 45.3, "durationSec": 4.6 }
                ],
                "holdSec": 0.8
              }],
              "voice": { "gender": "female", "id": "<engine voice id>", "rate": 1.0 },
              "music": { "file": "music.mp3", "duckDb": -18 },
              "output": { "width": 1920, "height": 1080, "fps": 30, "captions": true }
            }
            """;

        var plan = RenderPlan.Read(json);
        var again = RenderPlan.Read(plan.ToJson());

        Assert.Equal(("chart1>Q3", 45.3, "twelve percent"), (plan.Scenes[0].Beats[1].Draw, plan.Scenes[0].Beats[1].StartSec, plan.Scenes[0].Beats[1].Emphasis![0]));
        Assert.Equal((-18.0, 1920, true), (plan.Music!.DuckDb, plan.Output!.Width, plan.Output.Captions));
        Assert.Equal(plan.ToJson(), again.ToJson());
        Assert.Equal(plan.Scenes[0].Beats, again.Scenes[0].Beats, (a, b) => a.Draw == b.Draw && a.StartSec == b.StartSec && a.Audio == b.Audio);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"scenes\": 3}")]
    public void Read_NotAPlan_IsRefused(string json) => Assert.Throws<WidgetException>(() => RenderPlan.Read(json));

    [Fact]
    public void Read_TooLarge_IsRefused() =>
        Assert.Throws<WidgetException>(() => RenderPlan.Read(new string(' ', RenderPlan.MaxBytes + 1)));

    [Fact]
    public void Preview_Scenes_DrawsTheStripAndWritesTheScript()
    {
        var scene = Draft("scene-01", ["Hello <world> & you.", string.Empty]) with
        {
            Elements =
            [
                new DoodleElement("title", DoodleElementKind.Text, new DoodleBox(10, 10, 500, 100)) { Lines = ["A < B"], TextInk = DoodleInk.Accent },
                new DoodleElement("chart1", DoodleElementKind.Path, new DoodleBox(10, 200, 500, 300))
                {
                    Strokes = [new([new(0, 0), new(10, 10), new(20, 0)], 4, DoodleInk.Soft) { Closed = true }, new([new(0, 0), new(5, 5)], 4, DoodleInk.Ink)],
                    Labels = [new DoodleLabel("Q1", 5, 5, 20) { Anchor = DoodleAnchor.Middle }, new DoodleLabel("12", 5, 5, 20) { Anchor = DoodleAnchor.End }],
                },
                new DoodleElement("photo", DoodleElementKind.Image, new DoodleBox(600, 200, 300, 200)),
            ],
        };
        var timed = TimingPlanner.Lay([scene], (d, index) => TimingPlanner.Estimated(d.Beats[index].Beat.Spoken));

        var svg = ScenePreview.Svg(timed, "#AA0000");
        var script = ScenePreview.Script(timed, estimated: true);

        Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg, StringComparison.Ordinal);
        Assert.Contains("A &lt; B", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#AA0000\"", svg, StringComparison.Ordinal);
        Assert.Contains("<polygon", svg, StringComparison.Ordinal);
        Assert.Contains("text-anchor=\"middle\"", svg, StringComparison.Ordinal);
        Assert.Contains("text-anchor=\"end\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<world>", svg, StringComparison.Ordinal);
        Assert.StartsWith("# Doodle video plan: 1 scene, 0:04 (estimated at 150 words a minute)", script, StringComparison.Ordinal);
        Assert.Contains("- 0:00 draws title: “Hello <world> & you.”", script, StringComparison.Ordinal);
        Assert.Contains("holds\n", script, StringComparison.Ordinal);
        Assert.DoesNotContain("estimated", ScenePreview.Script(timed, estimated: false), StringComparison.Ordinal);
        Assert.Equal("1:05", ScenePreview.Clock(65.2));
    }

    private static SceneDraft Draft(string id, string[] spoken, SpecialInstructions? special = null)
    {
        var scene = new PlannedScene(id, SceneKind.Slide, 1, "A scene that has quite a long title indeed") { Special = special ?? SpecialInstructions.None };
        var beats = spoken.Select((text, index) => new BeatPlan(new PlannedBeat(null, text), index == 0 ? ["title"] : [], index == 0 ? "title" : null)).ToList();
        return new SceneDraft(scene, beats, []);
    }
}
