namespace NeuRail.Infrastructure.Data;

/// <summary>
/// One version of a workflow (R8.4): the document as it was, with the hash of its content. A version never changes
/// once it has a <see cref="Number"/>. A draft has none: it is what a run ran when the editor had unsaved changes
/// (R8.6), kept only while a run names it, and it gets a number if the same content is saved later.
/// </summary>
public sealed class WorkflowVersion : IWorkspaceOwned
{
    /// <summary>The length of a content hash: a SHA-256 in hex.</summary>
    public const int HashLength = RunRecord.WorkflowHashLength;

    /// <summary>The version's id; a run names its version by it.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project the workflow belongs to; deleting the project deletes its versions.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The workflow's id within the project, such as <c>main</c>.</summary>
    public required string WorkflowId { get; set; }

    /// <summary>The version's number within its workflow, from 1; none for a draft.</summary>
    public int? Number { get; set; }

    /// <summary>
    /// The SHA-256 of the workflow's content, in hex: its canonical JSON without the view (pan and zoom), so a save that
    /// only moved the view makes no version.
    /// </summary>
    public required string Hash { get; set; }

    /// <summary>The workflow as canonical JSON, the view included.</summary>
    public required string Document { get; set; }

    /// <summary>When the version was made (UTC); for a draft that was saved later, when it was saved.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>The id of the user who made it; none when unknown.</summary>
    public string? CreatedBy { get; set; }

    /// <summary>The number of the version this one restored, or none for an ordinary save.</summary>
    public int? RestoredFrom { get; set; }
}
