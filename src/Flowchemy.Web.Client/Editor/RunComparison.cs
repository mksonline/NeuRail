namespace Flowchemy.Web.Client.Editor;

/// <summary>
/// Two runs side by side, step by step (R1.58): for each widget that ran in either, its step in both and whether its
/// outcome changed (status, any output or a published result). Steps follow the canvas order, then widgets no longer on the canvas.
/// </summary>
public static class RunComparison
{
    /// <summary>Compares two runs.</summary>
    /// <param name="current">The run shown in the panel.</param>
    /// <param name="other">The run it is compared with.</param>
    /// <param name="canvasOrder">The widget ids on the canvas, in order.</param>
    /// <returns>One row per widget that ran in either run.</returns>
    public static IReadOnlyList<ComparedStep> Of(RunMonitor current, RunMonitor other, IEnumerable<string> canvasOrder)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(canvasOrder);
        var ran = current.Steps.Keys.Union(other.Steps.Keys, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var order = canvasOrder.Where(ran.Contains).ToList();
        order.AddRange(ran.Except(order, StringComparer.Ordinal).Order(StringComparer.Ordinal));
        return [.. order.Select(id =>
        {
            var mine = current.StepOf(id);
            var theirs = other.StepOf(id);
            var myResults = ResultsOf(current, id);
            var theirResults = ResultsOf(other, id);
            return new ComparedStep(
                id,
                current.LabelOf(id) is var label && label != id ? label : other.LabelOf(id),
                mine,
                theirs,
                Changed(mine, theirs) || !myResults.SequenceEqual(theirResults, StringComparer.Ordinal),
                myResults,
                theirResults);
        })];
    }

    // What a widget published, such as Text Output's result, which its outputs don't show.
    private static List<string> ResultsOf(RunMonitor run, string widgetId) =>
        [.. run.Results.Where(result => result.WidgetId == widgetId).Select(result => result.Text)];

    /// <summary>Whether a step's outcome differs between two runs: its status, or any output.</summary>
    /// <param name="mine">The step in one run, or <see langword="null"/> when it didn't run there.</param>
    /// <param name="theirs">The step in the other run.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool Changed(StepState? mine, StepState? theirs) =>
        mine?.Status != theirs?.Status
        || !(mine?.Outputs ?? []).Select(output => (output.PortId, output.Text))
            .SequenceEqual((theirs?.Outputs ?? []).Select(output => (output.PortId, output.Text)));
}

/// <summary>One widget in a comparison of two runs.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Label">Its label.</param>
/// <param name="Current">Its step in the run shown, or <see langword="null"/> when it didn't run there.</param>
/// <param name="Other">Its step in the run compared with.</param>
/// <param name="Changed">Whether the outcome differs: status, outputs or published results.</param>
/// <param name="CurrentResults">What the widget published in the run shown.</param>
/// <param name="OtherResults">What it published in the run compared with.</param>
public sealed record ComparedStep(
    string WidgetId, string Label, StepState? Current, StepState? Other, bool Changed, IReadOnlyList<string> CurrentResults, IReadOnlyList<string> OtherResults);
