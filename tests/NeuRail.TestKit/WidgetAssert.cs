using System.Text.Json.Nodes;
using NeuRail.Core.Widgets;

namespace NeuRail.TestKit;

/// <summary>Checks every widget needs (<c>docs/WIDGET_GUIDE.md</c> §10). Failures throw <see cref="WidgetAssertionException"/>.</summary>
public static class WidgetAssert
{
    /// <summary>
    /// Checks that a configured widget's properties survive a JSON round trip unchanged: what export writes, import
    /// reads back (golden rule 5).
    /// </summary>
    /// <typeparam name="TWidget">The widget under test.</typeparam>
    /// <param name="configure">Sets the property values to round-trip.</param>
    /// <exception cref="WidgetAssertionException">Reading the JSON reported issues, or the values changed.</exception>
    public static void RoundTrips<TWidget>(Action<TWidget>? configure = null)
        where TWidget : WidgetBase, new()
    {
        var original = new TWidget();
        configure?.Invoke(original);
        var json = WidgetPropertyBinder.Capture(original);

        var copy = new TWidget();
        var issues = WidgetPropertyBinder.Bind(copy, json);
        if (issues.Count > 0)
        {
            throw new WidgetAssertionException(
                $"{typeof(TWidget).Name} couldn't read its own properties back: "
                + string.Join("; ", issues.Select(issue => $"{issue.Code} {issue.Path}: {issue.Message}")));
        }

        var roundTripped = WidgetPropertyBinder.Capture(copy);
        if (!JsonNode.DeepEquals(json, roundTripped))
        {
            throw new WidgetAssertionException(
                $"{typeof(TWidget).Name} changed its properties in a JSON round trip. "
                + $"Before: {json.ToJsonString()} After: {roundTripped.ToJsonString()}");
        }
    }
}
