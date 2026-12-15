namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A file uploaded to a project. Its content is stored under a server-generated name (the id), never under the name
/// the user gave it, so file names can't be used for path traversal.
/// </summary>
public sealed class StoredFile : IWorkspaceOwned
{
    /// <summary>The longest file name kept for display.</summary>
    public const int MaxFileNameLength = 255;

    /// <summary>The file id, which is also its name on disk.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project the file was uploaded to.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The name the user uploaded, for display and for choosing a document parser, for example <c>sample.md</c>.</summary>
    public required string FileName { get; set; }

    /// <summary>The size in bytes.</summary>
    public long Length { get; set; }

    /// <summary>When the file was uploaded (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}
