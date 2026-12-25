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

    /// <summary>
    /// Where the run is. While it isn't <see cref="RunStage.Finished"/>, <see cref="Status"/> doesn't say how it ended:
    /// it still waits or runs, or the server stopped with it.
    /// </summary>
    public RunStage Stage { get; init; }

    /// <summary>What started it, such as <c>editor</c>, or <see langword="null"/> when unknown.</summary>
    public string? Trigger { get; init; }

    /// <summary>What a run that hasn't started waits for (R8.17, R8.18), one of <see cref="RunWaits"/>; <see langword="null"/> otherwise.</summary>
    public string? Waits { get; init; }

    /// <summary>Whether the run waits for the person who started it now: at a pause, or with a question (R8.18).</summary>
    public bool Paused { get; init; }

    /// <summary>Whether the caller may stop it: it still waits or runs, and the caller started it (R8.11).</summary>
    public bool CanStop { get; init; }
}

/// <summary>Where a stored run is (R8.8, R8.15).</summary>
public enum RunStage
{
    /// <summary>The run is over: it succeeded, failed or was stopped.</summary>
    Finished,

    /// <summary>The request is saved and waits for a worker.</summary>
    Queued,

    /// <summary>The run is going.</summary>
    Running,

    /// <summary>The server stopped or restarted while the run waited or ran; it didn't finish.</summary>
    Interrupted,
}
