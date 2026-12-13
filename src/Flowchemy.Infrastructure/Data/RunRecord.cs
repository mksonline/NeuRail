namespace Flowchemy.Infrastructure.Data;

/// <summary>
/// One run of a workflow, kept for Executions (R1.41, DEC-032): its outcome and the run's events as the browser saw
/// them, already redacted by the engine, so the Step Inspector can show it again and compare it with another run.
/// </summary>
public sealed class RunRecord : IWorkspaceOwned
{
    /// <summary>The longest workflow id.</summary>
    public const int MaxWorkflowIdLength = 64;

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

    /// <summary>How long the run took, in milliseconds.</summary>
    public long ElapsedMilliseconds { get; set; }

    /// <summary>The first error, shortened, for the list; none when the run succeeded.</summary>
    public string? Message { get; set; }

    /// <summary>Each widget's label when the run started, as a JSON object of id to label.</summary>
    public string Labels { get; set; } = "{}";

    /// <summary>The run's events as a JSON array, in the order they happened.</summary>
    public string Events { get; set; } = "[]";
}

/// <summary>How a stored run ended.</summary>
public enum RunRecordStatus
{
    /// <summary>Every step that ran succeeded.</summary>
    Succeeded,

    /// <summary>A step failed, or a check stopped the run before it started.</summary>
    Failed,

    /// <summary>The run was cancelled, or the browser closed the connection.</summary>
    Cancelled,
}
