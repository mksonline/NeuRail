using NeuRail.Core.Data;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Label arithmetic for widgets (DEC-099, rule of two: the media widgets, Document Writer and the file outputs): the
/// higher of two labels, an unknown one counting as nothing.
/// </summary>
internal static class Labels
{
    /// <summary>The higher of two labels.</summary>
    /// <param name="a">One label, or <see langword="null"/> when unknown.</param>
    /// <param name="b">The other.</param>
    /// <returns>The higher, or <see langword="null"/> when both are unknown.</returns>
    public static Sensitivity? Highest(Sensitivity? a, Sensitivity? b) => a is null ? b : b is null ? a : a > b ? a : b;
}
