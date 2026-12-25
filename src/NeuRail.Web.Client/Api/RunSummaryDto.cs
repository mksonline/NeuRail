using NeuRail.Core.Runs;

namespace NeuRail.Web.Client.Api;

/// <summary>A stored run in Executions (R1.41).</summary>
/// <param name="Id">The run id.</param>
/// <param name="ProjectId">The project it belongs to.</param>
/// <param name="ProjectName">The project's name now.</param>
/// <param name="WorkflowId">The workflow that ran, such as <c>main</c>.</param>
/// <param name="Status">How it ended.</param>
/// <param name="TargetWidgetId">The widget "Run this step" aimed at, or <see langword="null"/> for a whole run.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="ElapsedMilliseconds">How long it took.</param>
/// <param name="Message">Its first error, shortened, or <see langword="null"/>.</param>
public sealed record RunSummaryDto(
    Guid Id,
    Guid ProjectId,
    string ProjectName,
    string WorkflowId,
    RunStatus Status,
    string? TargetWidgetId,
    DateTime StartedAt,
    long ElapsedMilliseconds,
    string? Message)
{
    /// <summary>The user name of who started it (R4.11), or <see langword="null"/> when unknown, as for a run from before actors were recorded.</summary>
    public string? StartedBy { get; init; }

    /// <summary>Whether that user was an administrator when the run started, or <see langword="null"/> when unknown.</summary>
    public bool? StartedByAdministrator { get; init; }

    /// <summary>The SHA-256 of the workflow that ran, in hex (R4.9), or <see langword="null"/> when unknown.</summary>
    public string? WorkflowHash { get; init; }

    /// <summary>The number of the workflow version that ran (R8.7), or <see langword="null"/> for unsaved changes or a run from before versions.</summary>
    public int? WorkflowVersion { get; init; }

    /// <summary>Whether the run ran changes that weren't saved (R8.7): its workflow is kept as a draft while the run is.</summary>
    public bool UnsavedChanges { get; init; }

    /// <summary>What started it, such as <c>editor</c>, or <see langword="null"/> when unknown.</summary>
    public string? Trigger { get; init; }
}
