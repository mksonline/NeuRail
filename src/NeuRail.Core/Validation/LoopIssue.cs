namespace NeuRail.Core.Validation;

/// <summary>
/// The error for links that form a loop (FCH4005, R4.16, DEC-119): one wording for the server's check and for the
/// editor, which marks the route on the canvas, so a loop reads the same wherever it shows.
/// </summary>
public static class LoopIssue
{
    /// <summary>What to do instead of a loop: repeating is what a frame is for. Also the advice of a link refused for closing one.</summary>
    public const string FrameAdvice = "To repeat steps, put them in a frame: add For Each or Repeat Until and drop the steps into it.";

    /// <summary>The most characters of a widget's label a route shows; a longer one is cut.</summary>
    public const int MaxLabelLength = 40;

    /// <summary>The most widgets a route names before it sums up the rest.</summary>
    public const int MaxNamed = 8;

    /// <summary>
    /// A route in words, <c>A → B → A</c>, of a bounded length whatever the labels and however long the loop: labels
    /// are cut to <see cref="MaxLabelLength"/>, and past <see cref="MaxNamed"/> widgets the middle is summed up.
    /// </summary>
    /// <param name="labels">The widgets' labels, in flow order.</param>
    /// <returns>The text.</returns>
    public static string RouteText(IEnumerable<string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var names = labels.ToList();
        IEnumerable<string> shown = names.Count <= MaxNamed + 1
            ? names
            : [.. names.Take(MaxNamed - 1), $"… {names.Count - MaxNamed} more …", names[^1]];
        return string.Join(" → ", shown.Select(name => name.Length <= MaxLabelLength ? name : string.Concat(name.AsSpan(0, MaxLabelLength - 1), "…")));
    }

    /// <summary>Makes the error for a loop.</summary>
    /// <param name="route">The widgets' labels in flow order, ending with the first one again: <c>A</c>, <c>B</c>, <c>A</c>.</param>
    /// <returns>The FCH4005 error, without a path.</returns>
    public static ValidationIssue Of(IEnumerable<string> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return ValidationIssue.Error(IssueCodes.Cycle, $"The links form a loop: {RouteText(route)}.", $"Remove one link of the loop. {FrameAdvice}");
    }
}
