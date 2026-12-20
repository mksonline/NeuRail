using NeuRail.Core.Services;

namespace NeuRail.Widgets.Media.Shared;

/// <summary>
/// The speaking pace both voiced media widgets plan with (rule of two: Doodle Video and Audio Narration): 150 words a
/// minute before any voice exists, a target length met by changing the rate within ±10 %, and a 5 % tolerance before
/// FCH8301.
/// </summary>
internal static class SpeechPace
{
    /// <summary>Words per minute of the estimate.</summary>
    public const double WordsPerMinute = 150;

    /// <summary>The slowest rate a target may set.</summary>
    public const double MinRate = 0.9;

    /// <summary>The fastest rate a target may set.</summary>
    public const double MaxRate = 1.1;

    /// <summary>How far the output may miss its target before FCH8301, as a share.</summary>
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

    /// <summary>The rate that fits the speech into a target with fixed pauses, within ±10 %; 1 without a target.</summary>
    /// <param name="speechSec">The estimated speech at the natural pace, in seconds.</param>
    /// <param name="fixedSec">Pauses and other time the rate doesn't change.</param>
    /// <param name="targetSec">The target length, or null.</param>
    /// <returns>The rate.</returns>
    public static double Rate(double speechSec, double fixedSec, double? targetSec)
    {
        if (targetSec is not > 0 || speechSec <= 0)
        {
            return 1;
        }

        var room = targetSec.Value - fixedSec;
        return room <= 0 ? MaxRate : Math.Round(Math.Clamp(speechSec / room, MinRate, MaxRate), 3);
    }

    /// <summary>Whether a length misses its target by more than the tolerance.</summary>
    /// <param name="lengthSec">The length.</param>
    /// <param name="targetSec">The target, or null for none.</param>
    /// <returns>True when it misses.</returns>
    public static bool Missed(double lengthSec, double? targetSec) => targetSec is > 0 && Math.Abs(lengthSec - targetSec.Value) / targetSec.Value > Tolerance;
}
