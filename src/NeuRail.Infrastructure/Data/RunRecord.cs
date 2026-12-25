namespace NeuRail.Infrastructure.Data;

/// <summary>
/// One run of a workflow, kept for Executions (R1.41, DEC-032): the request as it was saved before the run (R8.8), its
/// outcome, and the run's events as the browser saw them, already redacted by the engine, so the Step Inspector can
/// show it again and compare it with another run.
/// </summary>
public sealed class RunRecord : IWorkspaceOwned
{
    /// <summary>The longest workflow id.</summary>
    public const int MaxWorkflowIdLength = 64;

    /// <summary>The length of a workflow hash: a SHA-256 in hex.</summary>
    public const int WorkflowHashLength = 64;

    /// <summary>The longest trigger name.</summary>
    public const int MaxTriggerLength = 16;

    /// <summary>The longest stored message.</summary>
    public const int MaxMessageLength = 300;

    /// <summary>The run id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project the run belongs to; deleting the project deletes its runs.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The workflow that ran, such as <c>main</c>.</summary>
    public required string WorkflowId { get; set; }

    /// <summary>The run's outcome.</summary>
    public RunRecordStatus Status { get; set; }

    /// <summary>The widget "Run this step" aimed at, or none for a whole run.</summary>
    public string? TargetWidgetId { get; set; }

    /// <summary>When the run started (UTC).</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>The id of the user who started the run (R4.9); none for a run from before actors were recorded.</summary>
    public string? StartedBy { get; set; }

    /// <summary>Whether that user was an administrator when the run started; none when unknown.</summary>
    public bool? StartedByAdministrator { get; set; }

    /// <summary>The SHA-256 of the workflow that ran, as its canonical JSON, in hex; none when unknown.</summary>
    public string? WorkflowHash { get; set; }

    /// <summary>
    /// The version of the workflow that ran (R8.6): a numbered one, or a draft when the editor had unsaved changes.
    /// None for a run from before versions, or once its draft is gone.
    /// </summary>
    public Guid? WorkflowVersionId { get; set; }

    /// <summary>What started the run, one of the <see cref="Audit.RunTriggers"/>; none when unknown.</summary>
    public string? Trigger { get; set; }

    /// <summary>
    /// The request as it was saved before anything ran (R8.8), as JSON: the options and the run's inputs. Who asked,
    /// in which workspace, as an administrator or not, the version and the trigger are this row's own columns. None for
    /// a run from before requests were saved.
    /// </summary>
    public string? Request { get; set; }

    /// <summary>
    /// How many events the run has had (R8.12): while it runs, how many are in its log; once it is over, how many it
    /// had in all, which is the position of its last event also when <see cref="Events"/> keeps fewer. 0 for a run
    /// from before the run log.
    /// </summary>
    public int EventCount { get; set; }

    /// <summary>How long the run took, in milliseconds.</summary>
    public long ElapsedMilliseconds { get; set; }

    /// <summary>The first error, shortened, for the list; none when the run succeeded.</summary>
    public string? Message { get; set; }

    /// <summary>Each widget's label when the run started, as a JSON object of id to label.</summary>
    public string Labels { get; set; } = "{}";

    /// <summary>The run's events as a JSON array, in the order they happened.</summary>
    public string Events { get; set; } = "[]";
}

/// <summary>Where a stored run is: how it ended, or that it waits or runs. Stored as its number; new values go at the end.</summary>
public enum RunRecordStatus
{
    /// <summary>Every step that ran succeeded.</summary>
    Succeeded,

    /// <summary>A step failed, or a check stopped the run before it started.</summary>
    Failed,

    /// <summary>The run was stopped by the person who started it, or ended at its pause limit.</summary>
    Cancelled,

    /// <summary>The request is saved and waits for a worker (R8.8).</summary>
    Queued,

    /// <summary>A worker runs it.</summary>
    Running,

    /// <summary>The server stopped or restarted while the run waited or ran (R8.15); it didn't finish.</summary>
    Interrupted,
}
