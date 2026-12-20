using NeuRail.Core.Services;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>A beat's voice: the clip's length and its word timings (character offsets into the beat's spoken text).</summary>
/// <param name="Duration">The clip's length.</param>
/// <param name="Words">Word timings inside the clip.</param>
/// <param name="Clip">The clip's name in the render plan (`audio/s03-b1.wav`), or null before the voice exists.</param>
internal sealed record BeatAudio(TimeSpan Duration, IReadOnlyList<WordTiming> Words, string? Clip);

/// <summary>A word underlined while it is said.</summary>
/// <param name="Text">The word or phrase.</param>
/// <param name="AtSec">When it is said, in seconds into the scene.</param>
internal sealed record TimedEmphasis(string Text, double AtSec);

/// <summary>A beat with its times inside the scene.</summary>
/// <param name="Plan">The beat.</param>
/// <param name="Audio">Its voice.</param>
/// <param name="StartSec">When it starts, in seconds into the scene.</param>
/// <param name="DurationSec">Its length.</param>
/// <param name="SilenceBeforeSec">The silence before its clip in the scene's audio.</param>
/// <param name="Emphasis">The words underlined while they are said.</param>
internal sealed record TimedBeat(BeatPlan Plan, BeatAudio Audio, double StartSec, double DurationSec, double SilenceBeforeSec, IReadOnlyList<TimedEmphasis> Emphasis)
{
    /// <summary>How long the drawing takes: 70 % of the beat.</summary>
    public double DrawSec => Math.Round(DurationSec * TimingPlanner.DrawShare, 3);
}

/// <summary>A scene with its times.</summary>
/// <param name="Draft">The planned scene.</param>
/// <param name="StartSec">When it starts in the video.</param>
/// <param name="DurationSec">Its length.</param>
/// <param name="HoldSec">How long the last drawing holds after the last beat.</param>
/// <param name="Beats">The timed beats.</param>
internal sealed record TimedScene(SceneDraft Draft, double StartSec, double DurationSec, double HoldSec, IReadOnlyList<TimedBeat> Beats);

/// <summary>
/// Doodle Video's timing (M13.2 plan §5 "Timing", "Target length"): audio first. Each beat lasts as long as its voice clip;
/// the drawing takes 70 % of it and holds for the rest; 0.3 s between beats, 0.8 s at the end of each scene; Pause after
/// adds 1 s and Hold N seconds holds the last drawing N s. Before any voice exists, clips are estimated at 150 words per
/// minute. A target length changes the speaking rate within ±10 % (Slow down's 0.9 applies on its scene first); the SAY
/// text is never cut.
/// </summary>
internal static class TimingPlanner
{
    /// <summary>Words per minute of the estimate.</summary>
    public const double WordsPerMinute = 150;

    /// <summary>The share of a beat the drawing takes.</summary>
    public const double DrawShare = 0.7;

    /// <summary>Seconds between beats.</summary>
    public const double BeatGap = 0.3;

    /// <summary>Seconds at the end of each scene.</summary>
    public const double SceneTail = 0.8;

    /// <summary>Seconds Pause after adds.</summary>
    public const double PauseAfterSec = 1;

    /// <summary>The length of a beat with nothing to say, in seconds.</summary>
    public const double SilentBeat = 2;

    /// <summary>The slowest rate a target may set.</summary>
    public const double MinRate = 0.9;

    /// <summary>The fastest rate a target may set.</summary>
    public const double MaxRate = 1.1;

    /// <summary>The rate Slow down applies on its scene.</summary>
    public const double SlowDownRate = 0.9;

    /// <summary>How far the video may miss its target before FCH8301, as a share.</summary>
    public const double Tolerance = 0.05;

    /// <summary>The estimated length of a text said at a rate.</summary>
    /// <param name="text">The spoken text.</param>
    /// <param name="rate">The rate (1 = natural).</param>
    /// <returns>The length.</returns>
    public static TimeSpan Estimate(string text, double rate = 1)
    {
        var words = WordTimings.Words(text ?? string.Empty).Count;
        return words == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Round(words / WordsPerMinute * 60 / rate, 3));
    }

    /// <summary>An estimated voice for a beat, with estimated word timings.</summary>
    /// <param name="text">The spoken text.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The estimated voice.</returns>
    public static BeatAudio Estimated(string text, double rate = 1)
    {
        var duration = Estimate(text, rate);
        return new BeatAudio(duration, WordTimings.Estimate(text ?? string.Empty, duration), null);
    }

    /// <summary>A scene's rate: the video's rate, times 0.9 when the scene says Slow down.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="rate">The video's rate.</param>
    /// <returns>The scene's rate.</returns>
    public static double SceneRate(PlannedScene scene, double rate) => Math.Round(scene.Special.SlowDown ? rate * SlowDownRate : rate, 3);

    /// <summary>
    /// The speaking rate that brings the estimated video nearest a target, within ±10 %; 1 without a target.
    /// </summary>
    /// <param name="drafts">The scenes.</param>
    /// <param name="targetSec">The target length in seconds, or null.</param>
    /// <returns>The rate.</returns>
    public static double ChooseRate(IReadOnlyList<SceneDraft> drafts, double? targetSec)
    {
        if (targetSec is not > 0)
        {
            return 1;
        }

        double speech = 0, fixedTime = 0;
        foreach (var draft in drafts)
        {
            var slow = draft.Scene.Special.SlowDown ? SlowDownRate : 1;
            foreach (var beat in draft.Beats)
            {
                var seconds = Estimate(beat.Beat.Spoken).TotalSeconds;
                if (seconds <= 0)
                {
                    fixedTime += SilentBeat;
                }
                else
                {
                    speech += seconds / slow;
                }
            }

            fixedTime += Tail(draft.Scene) + (Math.Max(0, draft.Beats.Count - 1) * BeatGap);
        }

        var room = targetSec.Value - fixedTime;
        return room <= 0 || speech <= 0 ? (speech <= 0 ? 1 : MaxRate) : Math.Round(Math.Clamp(speech / room, MinRate, MaxRate), 3);
    }

    /// <summary>Times every scene from its beats' voices.</summary>
    /// <param name="drafts">The scenes, in video order.</param>
    /// <param name="audio">Each beat's voice, by scene and beat index.</param>
    /// <returns>The timed scenes.</returns>
    public static List<TimedScene> Lay(IReadOnlyList<SceneDraft> drafts, Func<SceneDraft, int, BeatAudio> audio)
    {
        var scenes = new List<TimedScene>(drafts.Count);
        double start = 0;
        foreach (var draft in drafts)
        {
            var beats = new List<TimedBeat>(draft.Beats.Count);
            double at = 0;
            for (var index = 0; index < draft.Beats.Count; index++)
            {
                var plan = draft.Beats[index];
                var voice = audio(draft, index);
                var gap = index == 0 ? 0 : BeatGap;
                at += gap;
                var length = voice.Duration > TimeSpan.Zero ? Math.Round(voice.Duration.TotalSeconds, 3) : SilentBeat;
                beats.Add(new TimedBeat(plan, voice, Math.Round(at, 3), length, gap, Emphasis(draft.Scene, plan, voice, at)));
                at += length;
            }

            var hold = Tail(draft.Scene);
            var duration = Math.Round(at + hold, 3);
            scenes.Add(new TimedScene(draft, Math.Round(start, 3), duration, hold, beats));
            start += duration;
        }

        return scenes;
    }

    /// <summary>The video's length from its timed scenes.</summary>
    /// <param name="scenes">The scenes.</param>
    /// <returns>Seconds.</returns>
    public static double Length(IReadOnlyList<TimedScene> scenes) => scenes.Count == 0 ? 0 : Math.Round(scenes[^1].StartSec + scenes[^1].DurationSec, 3);

    /// <summary>Whether a length misses its target by more than 5 %.</summary>
    /// <param name="lengthSec">The length.</param>
    /// <param name="targetSec">The target, or null.</param>
    /// <returns>True when missed.</returns>
    public static bool Missed(double lengthSec, double? targetSec) => targetSec is > 0 && Math.Abs(lengthSec - targetSec.Value) / targetSec.Value > Tolerance;

    private static double Tail(PlannedScene scene) =>
        SceneTail + (scene.Special.PauseAfter ? PauseAfterSec : 0) + Math.Max(0, scene.Special.HoldSeconds);

    // HIGHLIGHT: the beat's own words, then the scene's HIGHLIGHT phrases, timed by the word that starts each phrase.
    private static List<TimedEmphasis> Emphasis(PlannedScene scene, BeatPlan plan, BeatAudio voice, double offset)
    {
        var phrases = plan.Beat.Highlight
            .Concat((scene.Highlight ?? string.Empty).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(phrase => phrase.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var found = new List<TimedEmphasis>();
        foreach (var phrase in phrases)
        {
            var at = plan.Beat.Spoken.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            var word = at < 0 ? null : voice.Words.FirstOrDefault(timing => timing.To > at);
            if (word is not null)
            {
                found.Add(new TimedEmphasis(phrase, Math.Round(offset + word.Start.TotalSeconds, 3)));
            }
        }

        return found;
    }
}
