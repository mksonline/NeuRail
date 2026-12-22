using System.Globalization;
using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>
/// What an issue is about, read from its path (AR-F13): the widget, and the property when the path points into one,
/// such as <c>widgets[2].properties.model</c>. The server's Check and the editor's own run monitor read paths the same way.
/// </summary>
/// <param name="WidgetId">The widget's id, or <see langword="null"/> when the path isn't inside a widget.</param>
/// <param name="Property">The property's id, or <see langword="null"/> when the path isn't inside a property.</param>
public readonly record struct IssueTarget(string? WidgetId, string? Property)
{
    private const string Prefix = "widgets[";
    private const string Properties = ".properties.";

    /// <summary>Reads the target of an issue's path.</summary>
    /// <param name="workflow">The workflow the path is in.</param>
    /// <param name="path">The issue's path.</param>
    /// <returns>The widget and the property; both <see langword="null"/> when the path isn't inside a widget.</returns>
    public static IssueTarget Of(WorkflowDocument workflow, string? path)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        if (path is null || !path.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return default;
        }

        var end = path.IndexOf(']', StringComparison.Ordinal);
        if (end <= Prefix.Length
            || !int.TryParse(path.AsSpan(Prefix.Length, end - Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || index >= workflow.Widgets.Count)
        {
            return default;
        }

        string? property = null;
        if (path.AsSpan(end + 1).StartsWith(Properties, StringComparison.Ordinal))
        {
            var rest = path.AsSpan(end + 1 + Properties.Length);
            var stop = rest.IndexOfAny('.', '[');
            var name = stop < 0 ? rest : rest[..stop];
            property = name.Length == 0 ? null : name.ToString();
        }

        return new IssueTarget(workflow.Widgets[index].Id, property);
    }
}
