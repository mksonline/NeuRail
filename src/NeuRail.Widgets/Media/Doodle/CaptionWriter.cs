using System.Globalization;
using System.Text;
using NeuRail.Core.Services;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>A caption: its text (one or two lines) and when it shows.</summary>
/// <param name="StartSec">When it shows, in seconds into the video.</param>
/// <param name="EndSec">When it goes.</param>
/// <param name="Lines">Its lines.</param>
internal sealed record Caption(double StartSec, double EndSec, IReadOnlyList<string> Lines);

/// <summary>
/// Doodle Video's captions (M13.2 plan §5 "Captions"): from each beat's spoken text and word timings, at most two lines of
/// 42 characters, cut at word boundaries and never across beats; written as SubRip (SRT).
/// </summary>
internal static class CaptionWriter
{
    /// <summary>The most characters a caption line holds.</summary>
    public const int LineLength = 42;

    /// <summary>The most lines a caption holds.</summary>
    public const int MaxLines = 2;

    /// <summary>The captions of every beat of the timed scenes.</summary>
    /// <param name="scenes">The timed scenes.</param>
    /// <returns>The captions in order.</returns>
    public static List<Caption> Captions(IReadOnlyList<TimedScene> scenes)
    {
        var captions = new List<Caption>();
        foreach (var scene in scenes)
        {
            foreach (var beat in scene.Beats)
            {
                captions.AddRange(Beat(beat.Plan.Beat.Spoken, beat.Audio.Words, scene.StartSec + beat.StartSec, beat.DurationSec));
            }
        }

        return captions;
    }

    /// <summary>The captions of one beat.</summary>
    /// <param name="text">The spoken text.</param>
    /// <param name="words">Word timings inside the clip (offsets into <paramref name="text"/>).</param>
    /// <param name="startSec">When the beat starts in the video.</param>
    /// <param name="durationSec">The beat's length.</param>
    /// <returns>The beat's captions; they never pass the beat's end.</returns>
    public static List<Caption> Beat(string text, IReadOnlyList<WordTiming> words, double startSec, double durationSec)
    {
        var captions = new List<Caption>();
        if (words.Count == 0)
        {
            return captions;
        }

        var end = startSec + durationSec;
        var lines = new List<string>();
        var line = new StringBuilder();
        var first = words[0];
        WordTiming? last = null;
        foreach (var word in words)
        {
            var piece = text[word.From..word.To];
            if (piece.Length > LineLength)
            {
                piece = piece[..LineLength];
            }

            if (line.Length > 0 && line.Length + 1 + piece.Length > LineLength)
            {
                lines.Add(line.ToString());
                line.Clear();
                if (lines.Count == MaxLines)
                {
                    captions.Add(Cue(first, last!, startSec, end, lines));
                    lines = [];
                    first = word;
                }
            }

            line.Append(line.Length > 0 ? " " : string.Empty).Append(piece);
            last = word;
        }

        if (line.Length > 0)
        {
            lines.Add(line.ToString());
        }

        if (lines.Count > 0)
        {
            captions.Add(Cue(first, last!, startSec, end, lines) with { EndSec = Math.Round(end, 3) });
        }

        // Each caption stays until the next one starts, so the screen never flickers empty mid-beat.
        for (var index = 0; index < captions.Count - 1; index++)
        {
            captions[index] = captions[index] with { EndSec = captions[index + 1].StartSec };
        }

        return captions;
    }

    /// <summary>Writes captions as SubRip text.</summary>
    /// <param name="captions">The captions.</param>
    /// <returns>The SRT text.</returns>
    public static string Srt(IReadOnlyList<Caption> captions)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < captions.Count; index++)
        {
            builder.Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append(Clock(captions[index].StartSec)).Append(" --> ").Append(Clock(captions[index].EndSec)).Append('\n');
            foreach (var line in captions[index].Lines)
            {
                builder.Append(line.Replace("-->", "->", StringComparison.Ordinal)).Append('\n');
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>A time as SRT writes it: `00:01:02,345`.</summary>
    /// <param name="seconds">Seconds.</param>
    /// <returns>The clock text.</returns>
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, seconds) * 1000));
        return string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00},{time.Milliseconds:000}");
    }

    private static Caption Cue(WordTiming first, WordTiming last, double startSec, double end, List<string> lines) =>
        new(Math.Round(startSec + first.Start.TotalSeconds, 3), Math.Round(Math.Min(end, startSec + last.Start.TotalSeconds + last.Length.TotalSeconds), 3), [.. lines]);
}
