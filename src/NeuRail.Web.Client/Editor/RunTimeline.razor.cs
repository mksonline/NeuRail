using System.Globalization;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Live Terminal's timeline (R3.5, the Step Inspector Timeline cut in R1.53): each finished or failed step in run
/// order, with its time as a bar whose width is its share of the longest step. A cached step or a failed one, which
/// reports no time, has no bar and says why.
/// </summary>
public sealed partial class RunTimeline
{
    /// <summary>Gets or sets the steps in run order.</summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<TimelineEntry> Entries { get; set; } = [];

    /// <summary>Gets or sets a widget's label by id.</summary>
    [Parameter]
    public Func<string, string> LabelOf { get; set; } = id => id;

    private long Longest => Entries.Where(entry => !entry.FromCache).Max(entry => entry.ElapsedMilliseconds) ?? 0;

    // The slowest and the costliest step get a mark after their time (DEC-091).
    private string MarkOf(TimelineEntry entry) =>
        (ReferenceEquals(entry, RunMonitor.SlowestOf(Entries)) ? " ⏱" : string.Empty)
        + (ReferenceEquals(entry, RunMonitor.CostliestOf(Entries)) ? " ¤" : string.Empty);

    private string NameOf(TimelineEntry entry) => entry.Item is { } item ? $"{LabelOf(entry.WidgetId)} ({IterationState.PlaceText(item, entry.IsTask)})" : LabelOf(entry.WidgetId);

    /// <summary>A step's time as the timeline shows it.</summary>
    /// <param name="entry">The step.</param>
    /// <returns>Such as <c>1.2 s</c>, <c>cached</c> or <c>failed</c>.</returns>
    public static string TimeText(TimelineEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry switch
        {
            { Status: StepStatus.Failed } => "failed",
            { FromCache: true } => "cached",
            _ => StepInspector.Seconds(entry.ElapsedMilliseconds)
                + (entry.Metrics.Usage?.TotalTokens is { } tokens ? string.Create(CultureInfo.InvariantCulture, $" · {tokens:N0} tokens") : string.Empty),
        };
    }

    // A bar at least 1% wide, so a quick step still shows; none for a cached or failed step.
    private string WidthStyle(TimelineEntry entry)
    {
        if (entry.FromCache || entry.ElapsedMilliseconds is not { } ms || Longest == 0)
        {
            return "width: 0";
        }

        var percent = Math.Max(1, ms * 100.0 / Longest);
        return string.Create(CultureInfo.InvariantCulture, $"width: {percent:0.#}%");
    }
}
