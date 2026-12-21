using NeuRail.Core.Runs;

namespace NeuRail.Core.Widgets;

/// <summary>Identifies one widget execution within a workflow run.</summary>
/// <param name="RunId">The id of the workflow run.</param>
/// <param name="WorkspaceId">The id of the workspace that owns the workflow.</param>
/// <param name="WidgetId">The id of the widget instance in the workflow.</param>
public sealed record RunInfo(string RunId, string WorkspaceId, string WidgetId)
{
    /// <summary>
    /// Whether the run is a draft, a plan preview or a final (DEC-089). A widget with a draft profile
    /// (<see cref="WidgetAttribute.DraftProfile"/>) renders less when it isn't <see cref="RunMode.Final"/>; others ignore it.
    /// </summary>
    public RunMode Mode { get; init; }

    /// <summary>The sample a draft renders (DEC-089); <see langword="null"/> in a final run, where everything is rendered.</summary>
    public SampleOptions? Sample { get; init; }
}
