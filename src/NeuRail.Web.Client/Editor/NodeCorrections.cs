using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// A widget's corrections in the editor (DEC-093): its <see cref="Editors.Overrides"/> property, read and written as
/// <see cref="Override"/>s. A change is a property edit like any other: the next run applies it and Save keeps it.
/// </summary>
public static class NodeCorrections
{
    /// <summary>The id of the widget's corrections property, or <see langword="null"/> when it takes none.</summary>
    /// <param name="node">The widget.</param>
    /// <returns>The property id.</returns>
    public static string? PropertyId(EditorNode node) =>
        node?.Descriptor?.Properties.FirstOrDefault(property => property.Editor == Editors.Overrides)?.Id;

    /// <summary>The widget's corrections; any entry that isn't one is left out.</summary>
    /// <param name="node">The widget.</param>
    /// <returns>The corrections.</returns>
    public static IReadOnlyList<Override> Of(EditorNode node)
    {
        if (PropertyId(node) is not { } id || node.Properties[id] is not JsonArray items)
        {
            return [];
        }

        var found = new List<Override>();
        foreach (var item in items)
        {
            if (Override.TryFromJson(item, out var correction))
            {
                found.Add(correction!);
            }
        }

        return found;
    }

    /// <summary>Replaces the widget's corrections.</summary>
    /// <param name="model">The editor's workflow.</param>
    /// <param name="node">The widget.</param>
    /// <param name="corrections">The new corrections; none clears the property.</param>
    /// <returns>Whether the widget takes corrections.</returns>
    public static bool Set(EditorModel model, EditorNode node, IReadOnlyList<Override> corrections)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (PropertyId(node) is not { } id)
        {
            return false;
        }

        model.SetProperty(node.Id, id, corrections.Count == 0 ? null : new JsonArray([.. corrections.Take(Override.MaxPerWidget).Select(correction => (JsonNode)correction.ToJson())]));
        return true;
    }

    /// <summary>The correction an action on an inference makes.</summary>
    /// <param name="inference">The inference.</param>
    /// <param name="action">What the user did.</param>
    /// <param name="value">The chosen or typed value (Choose, Edit), if any.</param>
    /// <param name="hint">The hint (Regenerate), if any.</param>
    /// <returns>The correction.</returns>
    public static Override Make(Inference inference, OverrideAction action, string? value = null, string? hint = null)
    {
        ArgumentNullException.ThrowIfNull(inference);
        return new Override(inference.Subject, inference.Kind, action, inference.Anchor)
        {
            Value = action switch
            {
                OverrideAction.Choose or OverrideAction.Edit => Cut(value ?? string.Empty, Override.MaxValueLength),
                OverrideAction.Confirm => inference.Answer is null ? null : Cut(inference.Answer, Override.MaxValueLength),
                _ => null,
            },
            Hint = action == OverrideAction.Regenerate && !string.IsNullOrWhiteSpace(hint) ? Cut(hint.Trim(), Override.MaxHintLength) : null,
        };
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
