using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Editor;

// Show as result (R9.4, DEC-160): whether a widget's own result shows in the run's output panel, by the rule the engine
// publishes by (ShownResults), and under which name.
public sealed partial class EditorModel
{
    /// <summary>Gets whether a widget shows a result when it runs.</summary>
    /// <param name="node">The widget.</param>
    /// <returns><see langword="true"/> when it does, by its own setting or by itself.</returns>
    public bool ShowsResult(EditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return ShowsResult(node, node.Result);
    }

    /// <summary>Turns a widget's result on or off.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="on">Whether it should show.</param>
    public void SetShowsResult(string id, bool on)
    {
        if (Find(id) is not { } node || ShowsResult(node) == on)
        {
            return;
        }

        // Back to deciding by itself where that gives the same, so the file holds a choice only when there is one.
        var settings = (node.Result ?? new ResultSettings()) with { Show = null, Outputs = on ? node.Result?.Outputs : null };
        SetResult(node, ShowsResult(node, settings) == on ? settings : settings with { Show = on });
    }

    /// <summary>Sets the name a widget's result shows under.</summary>
    /// <param name="id">The widget id.</param>
    /// <param name="port">The output, when the node names its outputs one by one; otherwise <see langword="null"/>.</param>
    /// <param name="name">The name; blank for none.</param>
    public void SetResultName(string id, string? port, string? name)
    {
        if (Find(id) is not { } node)
        {
            return;
        }

        var text = (name ?? string.Empty).Trim();
        text = text.Length > ResultSettings.MaxNameLength ? text[..ResultSettings.MaxNameLength] : text;
        var settings = node.Result ?? new ResultSettings();
        SetResult(node, port is not null && settings.Outputs is { } outputs
            ? settings with { Outputs = outputs.ToDictionary(pair => pair.Key, pair => pair.Key == port ? text : pair.Value, StringComparer.Ordinal) }
            : settings with { Name = text.Length == 0 ? null : text });
    }

    private bool ShowsResult(EditorNode node, ResultSettings? settings) => node.Descriptor is { } descriptor
        && (settings?.Show ?? (descriptor.PublishesResult || ShownResults.Of(
            descriptor, node.Properties, settings, port => _links.Exists(link => link.From.WidgetId == node.Id && link.From.PortId == port), FrameHolding(node.Id) is not null).Count > 0));

    private void SetResult(EditorNode node, ResultSettings settings)
    {
        node.Result = settings.IsEmpty() ? null : settings;
        Touch(node);
    }
}
