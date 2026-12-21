namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workflow of a project, stored as its canonical JSON (DEC-006): the same text export writes, so storage, export and
/// import can't drift apart.
/// </summary>
public sealed class ProjectWorkflow : IWorkspaceOwned
{
    /// <summary>The row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project the workflow belongs to.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The workflow id within the project, for example <c>main</c>.</summary>
    public required string WorkflowId { get; set; }

    /// <summary>The workflow document as canonical JSON.</summary>
    public required string Document { get; set; }

    /// <summary>Increases with every save; a save with an older version is rejected (optimistic concurrency).</summary>
    public int Version { get; set; }

    /// <summary>When the workflow was last saved (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>The id of the user who last saved the workflow (R4.9); none when unknown.</summary>
    public string? UpdatedBy { get; set; }
}
