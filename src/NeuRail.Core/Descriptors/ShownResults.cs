using System.Text.Json.Nodes;
using NeuRail.Core.Data;
using NeuRail.Core.Model;

namespace NeuRail.Core.Descriptors;

/// <summary>
/// Which of a widget's outputs show as results of the run (R9.4, DEC-160): the one rule behind the engine, which
/// publishes them, and the editor, which says on the card whether the widget shows its result.
/// </summary>
public static class ShownResults
{
    /// <summary>
    /// The outputs that stand for a widget's result: its first output, or every branch when the first one is a branch,
    /// as in If / Else. The output that feeds a frame (<see cref="FrameDescriptor.ItemOutput"/>) is never one, and neither
    /// is an output that names what a Hub links (<see cref="BuiltInDataTypes.Hub"/>).
    /// </summary>
    /// <param name="descriptor">The widget type.</param>
    /// <returns>The outputs; none for a widget without any.</returns>
    public static IReadOnlyList<PortDescriptor> MainOutputs(WidgetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        // What a Hub names (DEC-173) is for the outputs linked to it and has no text: never a result of its own.
        var outputs = descriptor.Outputs.Where(port => port.Id != descriptor.Frame?.ItemOutput && port.DataType != BuiltInDataTypes.Hub.Id).ToList();
        return outputs is [{ Branch: true }, ..] ? [.. outputs.Where(port => port.Branch)] : [.. outputs.Take(1)];
    }

    /// <summary>Finds the outputs a node shows.</summary>
    /// <param name="descriptor">The widget type.</param>
    /// <param name="properties">The node's property values, which an output per variable follows.</param>
    /// <param name="settings">The node's settings, or <see langword="null"/> for the default.</param>
    /// <param name="isLinked">Whether an output has a link, by port id.</param>
    /// <param name="insideFrame">Whether the node is a step inside a frame, which never shows by itself.</param>
    /// <returns>
    /// The outputs to show. By itself a widget shows its main output while nothing is linked to it; not one that sets run
    /// variables, whose values are read by name, nor an ontology, which describes data and isn't a result. A widget linked
    /// only by what tells another where to read (a table source, knowledge) reads nothing itself, so it shows nothing.
    /// </returns>
    public static IReadOnlyList<ShownResult> Of(
        WidgetDescriptor descriptor, JsonObject? properties, ResultSettings? settings, Func<string, bool> isLinked, bool insideFrame)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(isLinked);
        if (settings?.Show == false)
        {
            return [];
        }

        var name = string.IsNullOrWhiteSpace(settings?.Name) ? null : settings.Name.Trim();
        if (settings?.Outputs is { Count: > 0 } named)
        {
            return [.. descriptor.OutputsOf(properties).Where(port => named.ContainsKey(port.Id))
                .Select(port => new ShownResult(port, string.IsNullOrWhiteSpace(named[port.Id]) ? name : named[port.Id].Trim(), true))];
        }

        var main = MainOutputs(descriptor);
        if (settings?.Show == true)
        {
            return [.. main.Select(port => new ShownResult(port, name, true))];
        }

        return insideFrame || descriptor.VariablesProperty is not null || descriptor.Outputs.Any(port => PointsAtData(port) && isLinked(port.Id))
            ? []
            : [.. main.Where(port => port.DataType != BuiltInDataTypes.Ontology.Id && !isLinked(port.Id)).Select(port => new ShownResult(port, name, false))];
    }

    // An output that says where data is, without reading it: the widget linked to it does the reading (DEC-067). A Hub's
    // is one too (DEC-173): the outputs linked to it ask the agent, and the Hub answers nothing by itself then.
    private static bool PointsAtData(PortDescriptor port) =>
        port.DataType == BuiltInDataTypes.TableSource.Id || port.DataType == BuiltInDataTypes.Knowledge.Id || port.DataType == BuiltInDataTypes.Hub.Id;
}

/// <summary>One output a node shows as a result.</summary>
/// <param name="Port">The output.</param>
/// <param name="Name">The name to show it under, or <see langword="null"/> for none.</param>
/// <param name="Asked">Whether someone asked for it, rather than the default: the widget then makes the output even with nothing linked to it.</param>
public sealed record ShownResult(PortDescriptor Port, string? Name, bool Asked);
