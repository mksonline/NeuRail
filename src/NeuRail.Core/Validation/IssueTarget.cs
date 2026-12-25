using System.Globalization;
using System.Text.Json.Serialization;
using NeuRail.Core.Model;

namespace NeuRail.Core.Validation;

/// <summary>
/// What an issue is about, by the ids a person sees on the canvas (R7.12, DEC-146): a widget, and in it a property or a
/// port; a link; or a frame. The editor, Check, a refused run and a failed step all carry it, so a click goes to the same
/// place from each. An issue's <see cref="ValidationIssue.Path"/> says where it is in the file.
/// </summary>
public sealed record IssueTarget
{
    private const string Properties = ".properties.";

    /// <summary>The widget whose card shows the issue; <see langword="null"/> when it is about the workflow as a whole.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WidgetId { get; init; }

    /// <summary>The widget's property, by id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Property { get; init; }

    /// <summary>The widget's port, by id: an input or an output.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Port { get; init; }

    /// <summary>The link, as the workflow writes it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Link? Link { get; init; }

    /// <summary>The frame, by id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Frame { get; init; }

    /// <summary>
    /// Reads what an issue's path points at: <c>widgets[2].properties.model</c> is a widget's property; <c>links[1]</c> is
    /// the link, on the card and the port it goes into (<c>links[1].from</c>: it comes from); <c>frames[0]</c> is the
    /// frame, on its owner's card (<c>frames[0].widgets[1]</c>: on that member's).
    /// </summary>
    /// <param name="workflow">The workflow the path is in.</param>
    /// <param name="path">The issue's path, relative to the workflow.</param>
    /// <returns>The target, or <see langword="null"/> when the path points at none of these.</returns>
    public static IssueTarget? Of(WorkflowDocument workflow, string? path)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        if (path is null)
        {
            return null;
        }

        if (Item(path, "widgets", workflow.Widgets, out var rest) is { } widget)
        {
            return new IssueTarget { WidgetId = widget.Id, Property = PropertyIn(rest) };
        }

        if (Item(path, "links", workflow.Links, out rest) is { } link)
        {
            // An end that names no widget of the workflow has no card, so the link stands alone.
            var end = PortAddress.TryParse(rest == ".from" ? link.From : link.To, out var address) && workflow.Widgets.Any(each => each.Id == address.WidgetId) ? address : (PortAddress?)null;
            return new IssueTarget { WidgetId = end?.WidgetId, Port = end?.PortId, Link = link };
        }

        if (Item(path, "frames", workflow.Frames, out rest) is { } frame)
        {
            var about = Item(rest.TrimStart('.'), "widgets", frame.Widgets, out _) ?? frame.Owner;
            return new IssueTarget { WidgetId = workflow.Widgets.FirstOrDefault(each => each.Id == about)?.Id, Frame = frame.Id };
        }

        return null;
    }

    // The item "name[index]" at the start of a path, and what follows it.
    private static T? Item<T>(string path, string name, IReadOnlyList<T>? items, out string rest)
        where T : class
    {
        rest = string.Empty;
        var end = path.IndexOf(']', StringComparison.Ordinal);
        if (items is null || end < 0 || !path.StartsWith(name + "[", StringComparison.Ordinal)
            || !int.TryParse(path.AsSpan(name.Length + 1, end - name.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || index >= items.Count)
        {
            return null;
        }

        rest = path[(end + 1)..];
        return items[index];
    }

    private static string? PropertyIn(string rest) =>
        rest.StartsWith(Properties, StringComparison.Ordinal) ? PropertyOf(rest[Properties.Length..]) : null;

    /// <summary>The property a widget's own issue path starts with: <c>fields</c> for <c>fields.client</c>.</summary>
    /// <param name="path">The path within the widget's properties.</param>
    /// <returns>The property's id, or <see langword="null"/> when the path names none.</returns>
    internal static string? PropertyOf(string path)
    {
        var stop = path.AsSpan().IndexOfAny('.', '[');
        var name = stop < 0 ? path : path[..stop];
        return name.Length == 0 ? null : name;
    }
}
