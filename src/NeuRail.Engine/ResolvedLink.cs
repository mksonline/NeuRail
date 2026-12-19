using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Engine;

/// <summary>A link whose two ends were found: an output port of one widget and an input port of another (or the same).</summary>
/// <param name="index">The link's position in the workflow's link list.</param>
/// <param name="from">The widget the value comes from.</param>
/// <param name="fromPort">The output port the value comes from.</param>
/// <param name="to">The widget the value goes to.</param>
/// <param name="toPort">The input port the value goes to.</param>
/// <param name="converter">Converts the value when the ports' data types differ; <see langword="null"/> when they match.</param>
/// <param name="name">The named input the link feeds ("+ input"), or <see langword="null"/>.</param>
internal sealed class ResolvedLink(
    int index, AnalyzedWidget from, PortDescriptor fromPort, AnalyzedWidget to, PortDescriptor toPort, IDataConverter? converter, string? name)
{
    /// <summary>The named input the link feeds, or <see langword="null"/> for a plain link.</summary>
    public string? Name { get; } = name;

    /// <summary>The link's position in the workflow's link list.</summary>
    public int Index { get; } = index;

    /// <summary>The widget the value comes from.</summary>
    public AnalyzedWidget From { get; } = from;

    /// <summary>The output port the value comes from.</summary>
    public PortDescriptor FromPort { get; } = fromPort;

    /// <summary>The widget the value goes to.</summary>
    public AnalyzedWidget To { get; } = to;

    /// <summary>The input port the value goes to.</summary>
    public PortDescriptor ToPort { get; } = toPort;

    /// <summary>Converts the value when the ports' data types differ.</summary>
    public IDataConverter? Converter { get; } = converter;

    /// <summary>Whether the input the link feeds is set to "If a source fails: continue" (R1.48).</summary>
    public bool Continues => To.InputSettings(ToPort.Id).IfSourceFails == SourceFailure.Continue;
}
