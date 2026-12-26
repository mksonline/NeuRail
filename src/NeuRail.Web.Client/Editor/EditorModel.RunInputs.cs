using NeuRail.Core.References;
using NeuRail.Core.Services;

namespace NeuRail.Web.Client.Editor;

// Run inputs (R2.18): Variables has a row for each value a run asks for; the run panel asks for them before each run.
public sealed partial class EditorModel
{
    /// <summary>
    /// Lists the values the workflow asks for before a run (<see cref="Core.Descriptors.WidgetDescriptor.RunInputs"/>), in
    /// canvas order. Rows that can't be read are left out: the card's badge and Check report them.
    /// </summary>
    /// <returns>The inputs, each name once.</returns>
    public IReadOnlyList<RunInput> RunInputs() =>
        [.. _nodes.SelectMany(node => node.Descriptor?.RunInputs(node.Properties) ?? []).DistinctBy(input => input.Name, ReferenceNames.Comparer)];
}
