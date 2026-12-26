using NeuRail.Core.Data;

namespace NeuRail.Engine;

/// <summary>
/// Which widgets a run's pins stand in for (DEC-091). A widget is pinned when every one of its linked outputs has a pin
/// of the port's type; it then doesn't run, and the widgets that only feed pinned widgets are left out of the run. Pins
/// apply to widgets outside frames that own none; others are ignored, as are pins whose value doesn't fit the port.
/// </summary>
internal static class PinPlan
{
    /// <summary>The pinned widgets and their outputs, by widget id.</summary>
    /// <param name="order">The run order.</param>
    /// <param name="pins">The run's pins.</param>
    /// <returns>Each pinned widget's outputs by port id.</returns>
    public static Dictionary<string, Dictionary<string, object>> Pinned(IReadOnlyList<AnalyzedWidget> order, IReadOnlyList<PortPin> pins)
    {
        var pinned = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        if (pins.Count == 0)
        {
            return pinned;
        }

        foreach (var widget in order.Where(widget => widget.Frame is null && widget.OwnedFrame is null))
        {
            var ports = pins
                .Where(pin => pin.WidgetId == widget.Id && widget.Outputs.FirstOrDefault(port => port.Id == pin.PortId) is { } port && Fits(pin.Value, port.DataType))
                .GroupBy(pin => pin.PortId, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => As(group.Last().Value, widget.Outputs.First(port => port.Id == group.Key).DataType), StringComparer.Ordinal);
            var linked = widget.Outgoing.Select(link => link.FromPort.Id).Distinct(StringComparer.Ordinal).ToList();
            if (ports.Count > 0 && linked.All(ports.ContainsKey))
            {
                pinned[widget.Id] = ports;
            }
        }

        return pinned;
    }

    /// <summary>The run order without the widgets whose outputs go only to pinned widgets, or to widgets left out for that reason.</summary>
    /// <param name="order">The run order, upstream first.</param>
    /// <param name="pinned">The pinned widgets' ids.</param>
    /// <returns>The widgets still to run, in order.</returns>
    public static List<AnalyzedWidget> WithoutPinnedUpstream(IReadOnlyList<AnalyzedWidget> order, IReadOnlyCollection<string> pinned)
    {
        var left = new HashSet<string>(StringComparer.Ordinal);
        if (pinned.Count > 0)
        {
            // Downstream first, so a widget's consumers are decided before it.
            foreach (var widget in order.Reverse())
            {
                if (!pinned.Contains(widget.Id)
                    && widget.Frame is null
                    && widget.OwnedFrame is null
                    && widget.Outgoing.Count > 0
                    && widget.Outgoing.All(link => pinned.Contains(link.To.Id) || left.Contains(link.To.Id)))
                {
                    left.Add(widget.Id);
                }
            }
        }

        return [.. order.Where(widget => !left.Contains(widget.Id))];
    }

    // Text is pinned on a text output, and on an answer, such as a Hub's (DEC-173): the pinned text is the answer, with no source.
    private static bool Fits(object value, string dataType) => value switch
    {
        string => dataType == BuiltInDataTypes.Text.Id || dataType == BuiltInDataTypes.Answer.Id,
        Table => dataType == BuiltInDataTypes.Table.Id,
        _ => false,
    };

    private static object As(object value, string dataType) =>
        value is string text && dataType == BuiltInDataTypes.Answer.Id ? new Answer(text, []) : value;
}
