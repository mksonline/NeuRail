using System.Text.Json;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// What changed between two versions of a workflow (R8.5), in the editor's words: widgets added, removed and changed
/// (which properties, the label, the widget's version, how an input combines), links added and removed, frames, and
/// how many widgets only moved. The view (pan and zoom) is left out, as it is from a version's content.
/// </summary>
public static class WorkflowComparison
{
    /// <summary>Compares two versions of a workflow.</summary>
    /// <param name="from">The older workflow.</param>
    /// <param name="to">The newer workflow.</param>
    /// <param name="catalog">The widget catalog, for the widgets' and the properties' names.</param>
    /// <returns>The changes, widgets first, then links; empty when the two have the same content.</returns>
    public static IReadOnlyList<WorkflowChange> Of(WorkflowDocument from, WorkflowDocument to, IReadOnlyCollection<WidgetDescriptor> catalog)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(catalog);
        var descriptors = catalog.GroupBy(descriptor => descriptor.TypeId, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var before = ById(from.Widgets);
        var after = ById(to.Widgets);
        var changes = new List<WorkflowChange>();
        if (from.Name != to.Name)
        {
            changes.Add(new WorkflowChange(WorkflowChangeKind.Changed, null, $"The workflow was renamed from \"{from.Name}\" to \"{to.Name}\"."));
        }

        changes.AddRange(to.Widgets.Where(node => !before.ContainsKey(node.Id))
            .Select(node => new WorkflowChange(WorkflowChangeKind.Added, node.Id, $"Added {Name(node, descriptors)}.")));
        changes.AddRange(from.Widgets.Where(node => !after.ContainsKey(node.Id))
            .Select(node => new WorkflowChange(WorkflowChangeKind.Removed, node.Id, $"Removed {Name(node, descriptors)}.")));
        var moved = 0;
        foreach (var node in to.Widgets)
        {
            if (!before.TryGetValue(node.Id, out var old))
            {
                continue;
            }

            var what = Differences(old, node, descriptors);
            if (what.Count > 0)
            {
                changes.Add(new WorkflowChange(WorkflowChangeKind.Changed, node.Id, $"Changed {Name(node, descriptors)}: {string.Join(", ", what)}."));
            }
            else if (old.Position != node.Position)
            {
                moved++;
            }
        }

        var oldLinks = from.Links.Select(LinkText).ToHashSet(StringComparer.Ordinal);
        var newLinks = to.Links.Select(LinkText).ToHashSet(StringComparer.Ordinal);
        changes.AddRange(to.Links.Where(link => !oldLinks.Contains(LinkText(link)))
            .Select(link => new WorkflowChange(WorkflowChangeKind.Added, null, $"Linked {LinkText(link)}.")));
        changes.AddRange(from.Links.Where(link => !newLinks.Contains(LinkText(link)))
            .Select(link => new WorkflowChange(WorkflowChangeKind.Removed, null, $"Unlinked {LinkText(link)}.")));
        if (Json(from.Frames) != Json(to.Frames))
        {
            changes.Add(new WorkflowChange(WorkflowChangeKind.Changed, null, "The frames changed: which widgets a loop or group holds, or where its frame is."));
        }

        if (moved > 0)
        {
            changes.Add(new WorkflowChange(WorkflowChangeKind.Changed, null, moved == 1 ? "1 widget was moved." : $"{moved} widgets were moved."));
        }

        return changes;
    }

    private static Dictionary<string, WidgetNode> ById(IReadOnlyList<WidgetNode> widgets) =>
        widgets.GroupBy(node => node.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    // What differs between a widget's two versions, by the names its side panel shows; a move alone isn't listed.
    private static List<string> Differences(WidgetNode old, WidgetNode node, Dictionary<string, WidgetDescriptor> descriptors)
    {
        var what = new List<string>();
        if (old.Type != node.Type)
        {
            what.Add("its type");
        }

        if (old.Version != node.Version)
        {
            what.Add($"version {old.Version} to {node.Version}");
        }

        if ((old.Label ?? string.Empty) != (node.Label ?? string.Empty))
        {
            what.Add("its label");
        }

        var labels = descriptors.TryGetValue(node.Type, out var descriptor)
            ? descriptor.Properties.GroupBy(property => property.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Label, StringComparer.Ordinal)
            : [];
        var keys = (old.Properties?.Select(property => property.Key) ?? []).Union(node.Properties?.Select(property => property.Key) ?? [], StringComparer.Ordinal);
        what.AddRange(keys
            .Where(key => (old.Properties?[key]?.ToJsonString() ?? "null") != (node.Properties?[key]?.ToJsonString() ?? "null"))
            .Select(key => labels.GetValueOrDefault(key) ?? key));
        if (Json(old.Inputs) != Json(node.Inputs))
        {
            what.Add("how its inputs combine");
        }

        if (Json(old.Result) != Json(node.Result))
        {
            what.Add("how it shows its result");
        }

        if (Json(old.Breakpoints) != Json(node.Breakpoints))
        {
            what.Add("its breakpoints");
        }

        return what;
    }

    private static string Name(WidgetNode node, Dictionary<string, WidgetDescriptor> descriptors)
    {
        var type = descriptors.TryGetValue(node.Type, out var descriptor) ? descriptor.Name : node.Type;
        return string.IsNullOrWhiteSpace(node.Label) || node.Label == type ? $"{type} ({node.Id})" : $"{type} \"{node.Label}\"";
    }

    private static string LinkText(Link link) => link.Name is { Length: > 0 } name ? $"{link.From} → {link.To} as {name}" : $"{link.From} → {link.To}";

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
}

/// <summary>One difference between two versions of a workflow.</summary>
/// <param name="Kind">Whether something was added, removed or changed.</param>
/// <param name="WidgetId">The widget it is about, or <see langword="null"/> for a link, a frame or the workflow itself.</param>
/// <param name="Text">The change in a sentence.</param>
public sealed record WorkflowChange(WorkflowChangeKind Kind, string? WidgetId, string Text);

/// <summary>What kind of difference a <see cref="WorkflowChange"/> is.</summary>
public enum WorkflowChangeKind
{
    /// <summary>In the newer version only.</summary>
    Added,

    /// <summary>In the older version only.</summary>
    Removed,

    /// <summary>In both, and different.</summary>
    Changed,
}
