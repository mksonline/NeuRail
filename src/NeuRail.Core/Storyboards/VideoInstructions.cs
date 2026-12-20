using System.Globalization;
using System.Text.RegularExpressions;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Storyboards;

/// <summary>A video storyboard's header (Length, Intro, Outro), read by <see cref="VideoInstructions.Header"/>.</summary>
/// <param name="LengthMinutes">The target length in minutes, or null.</param>
/// <param name="Intro">The intro's text (what to say, quoted, and what to show), or null.</param>
/// <param name="Outro">The outro's text, or null.</param>
public sealed record VideoHeader(double? LengthMinutes, string? Intro, string? Outro);

/// <summary>A slide's or scene's SPECIAL instructions (help "Special instructions"), read by <see cref="VideoInstructions.Specials"/>.</summary>
public sealed record SpecialInstructions
{
    /// <summary>No instructions.</summary>
    public static SpecialInstructions None { get; } = new();

    /// <summary>Skip in video: the slide stays in the deck but is left out of the video.</summary>
    public bool Skip { get; init; }

    /// <summary>Slow down: the narrator speaks more slowly (0.9) on this slide.</summary>
    public bool SlowDown { get; init; }

    /// <summary>Pause after: a silent second before the next slide.</summary>
    public bool PauseAfter { get; init; }

    /// <summary>Hold N seconds: the finished drawing stays this long; 0 for none.</summary>
    public double HoldSeconds { get; init; }

    /// <summary>No music: music is muted for this slide.</summary>
    public bool NoMusic { get; init; }

    /// <summary>Say it like this: how to pronounce words.</summary>
    public IReadOnlyList<Pronunciation> Pronunciations { get; init; } = [];

    /// <summary>Values that aren't instructions, kept as written (FCH8314).</summary>
    public IReadOnlyList<string> Unknown { get; init; } = [];

    /// <summary>These instructions, with another's filling what these leave unset (first wins).</summary>
    /// <param name="other">The lower-priority instructions.</param>
    /// <returns>The merged instructions.</returns>
    public SpecialInstructions Over(SpecialInstructions other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new SpecialInstructions
        {
            Skip = Skip || other.Skip,
            SlowDown = SlowDown || other.SlowDown,
            PauseAfter = PauseAfter || other.PauseAfter,
            HoldSeconds = HoldSeconds > 0 ? HoldSeconds : other.HoldSeconds,
            NoMusic = NoMusic || other.NoMusic,
            Pronunciations = [.. Pronunciations, .. other.Pronunciations.Where(said => !Pronunciations.Any(mine => string.Equals(mine.Word, said.Word, StringComparison.OrdinalIgnoreCase)))],
            Unknown = [.. Unknown, .. other.Unknown],
        };
    }
}

/// <summary>
/// Reads the video instructions shared by Doodle Video and Audio Narration (M13.2 plan §3 C4): a VIDEO storyboard's
/// header fields and the SPECIAL values of slides and scenes, into typed records, with unknown values reported with their
/// line number. Builds on <see cref="StoryboardParser"/>.
/// </summary>
public static partial class VideoInstructions
{
    /// <summary>The longest target length, in minutes.</summary>
    public const double MaxMinutes = 60;

    /// <summary>The longest hold, in seconds.</summary>
    public const double MaxHoldSeconds = 30;

    /// <summary>Reads a video storyboard's header fields.</summary>
    /// <param name="storyboard">The parsed storyboard.</param>
    /// <param name="issues">Receives an issue for a Length that isn't a duration.</param>
    /// <returns>The header.</returns>
    public static VideoHeader Header(StoryboardDocument storyboard, ICollection<ValidationIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(storyboard);
        ArgumentNullException.ThrowIfNull(issues);
        double? minutes = null;
        if (storyboard.Header.FirstOrDefault(field => string.Equals(field.Label, "Length", StringComparison.OrdinalIgnoreCase)) is { } length)
        {
            minutes = Minutes(length.Text);
            if (minutes is null)
            {
                issues.Add(ValidationIssue.Warning(IssueCodes.UnknownSpecial, $"Line {length.Line}: \"Length: {Cut(length.Text)}\" isn't a length, so the video keeps its natural pace.", "Write it as \"Length: 4 minutes\" or \"Length: 90 seconds\"."));
            }
        }

        return new VideoHeader(minutes, Text(storyboard.Field("Intro")), Text(storyboard.Field("Outro")));
    }

    /// <summary>Reads SPECIAL values: one per line or separated by semicolons.</summary>
    /// <param name="values">Each SPECIAL field's text with its line (0 when unknown, as in a deck manifest).</param>
    /// <returns>The instructions; unknown values are kept in <see cref="SpecialInstructions.Unknown"/>.</returns>
    public static SpecialInstructions Specials(IEnumerable<(string Text, int Line)> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var found = new SpecialInstructions();
        var pronunciations = new List<Pronunciation>();
        var unknown = new List<string>();
        foreach (var (text, line) in values)
        {
            foreach (var raw in (text ?? string.Empty).Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var value = raw.TrimStart('-', '•', ' ').TrimEnd('.');
                if (value.Length == 0)
                {
                    continue;
                }

                if (SayItLikePattern().Match(value) is { Success: true } say)
                {
                    foreach (var pair in say.Groups["pairs"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var equals = pair.IndexOf('=', StringComparison.Ordinal);
                        if (equals > 0 && equals < pair.Length - 1)
                        {
                            pronunciations.Add(new Pronunciation(pair[..equals].Trim().Trim('"', '“', '”'), pair[(equals + 1)..].Trim().Trim('"', '“', '”')));
                        }
                        else
                        {
                            unknown.Add(Where(line) + value);
                        }
                    }

                    continue;
                }

                var simple = string.Join(' ', value.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
                if (HoldPattern().Match(simple) is { Success: true } hold)
                {
                    found = found with { HoldSeconds = Math.Clamp(double.Parse(hold.Groups["n"].Value, CultureInfo.InvariantCulture), 0, MaxHoldSeconds) };
                    continue;
                }

                found = simple switch
                {
                    "skip in video" or "skip" or "skip in the video" => found with { Skip = true },
                    "slow down" or "slower" => found with { SlowDown = true },
                    "pause after" or "pause" => found with { PauseAfter = true },
                    "no music" or "mute music" => found with { NoMusic = true },
                    _ => Unknown(found, unknown, Where(line) + value),
                };
            }
        }

        return found with { Pronunciations = pronunciations, Unknown = unknown };
    }

    /// <summary>Reads a length such as <c>about 4 minutes</c>, <c>4 min</c>, <c>90 seconds</c> or <c>4:30</c>.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Minutes between 0.1 and <see cref="MaxMinutes"/>, or null.</returns>
    public static double? Minutes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        double? minutes = null;
        if (ClockPattern().Match(text) is { Success: true } clock)
        {
            minutes = int.Parse(clock.Groups["m"].Value, CultureInfo.InvariantCulture) + (int.Parse(clock.Groups["s"].Value, CultureInfo.InvariantCulture) / 60.0);
        }
        else if (LengthPattern().Match(text) is { Success: true } length)
        {
            var number = double.Parse(length.Groups["n"].Value, CultureInfo.InvariantCulture);
            minutes = length.Groups["unit"].Value.StartsWith("s", StringComparison.OrdinalIgnoreCase) ? number / 60 : number;
        }

        return minutes is >= 0.1 and <= MaxMinutes ? minutes : null;
    }

    private static SpecialInstructions Unknown(SpecialInstructions found, List<string> unknown, string value)
    {
        unknown.Add(value);
        return found;
    }

    private static string Where(int line) => line > 0 ? $"line {line}: " : string.Empty;

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Cut(string text) => text.Length > 60 ? text[..60] + "…" : text;

    [GeneratedRegex(@"^say\s+it\s+like\s+this\s*:\s*(?<pairs>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SayItLikePattern();

    [GeneratedRegex(@"^hold\s+(?:for\s+)?(?<n>\d{1,2}(?:\.\d+)?)\s*(?:s|sec|secs|second|seconds)?$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HoldPattern();

    [GeneratedRegex(@"(?<n>\d{1,3}(?:\.\d+)?)\s*(?<unit>minutes?|mins?|m\b|seconds?|secs?|s\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LengthPattern();

    [GeneratedRegex(@"\b(?<m>\d{1,2}):(?<s>[0-5]\d)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ClockPattern();
}
