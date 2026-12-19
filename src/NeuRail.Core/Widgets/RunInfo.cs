namespace NeuRail.Core.Widgets;

/// <summary>Identifies one widget execution within a workflow run.</summary>
/// <param name="RunId">The id of the workflow run.</param>
/// <param name="WorkspaceId">The id of the workspace that owns the workflow.</param>
/// <param name="WidgetId">The id of the widget instance in the workflow.</param>
public sealed record RunInfo(string RunId, string WorkspaceId, string WidgetId);
