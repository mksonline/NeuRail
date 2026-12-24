namespace NeuRail.Infrastructure.Data;

/// <summary>
/// What people said about one table or view, file or sheet (the edit layer, iteration 6): better names, descriptions,
/// what is confirmed or hidden, and tags changed with a reason. NeuRail's own description (<see cref="SourceDescription"/>)
/// is made again without touching it. It holds names, texts and labels, never a value of the source.
/// </summary>
public sealed class SourceEdit : IWorkspaceOwned
{
    /// <summary>The most tables and files of a workspace with edits; edits are never trimmed, so a save beyond it is refused.</summary>
    public const int MaxPerWorkspace = 2_000;

    /// <summary>The longest <see cref="Edits"/>, in characters.</summary>
    public const int MaxEditsLength = 1024 * 1024;

    /// <summary>Gets or sets the row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the source, as <see cref="SourceDescription.Source"/> writes it.</summary>
    public required string Source { get; set; }

    /// <summary>Gets or sets the table or the file's path, as <see cref="SourceDescription.Table"/> writes it.</summary>
    public required string Table { get; set; }

    /// <summary>Gets or sets the object, as <see cref="SourceDescription.Object"/> writes it.</summary>
    public required string Object { get; set; }

    /// <summary>Gets or sets the source as people write it: a credential's name, or a store's reference.</summary>
    public required string SourceName { get; set; }

    /// <summary>Gets or sets the object's name exactly as its source wrote it when it was last edited.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the edits, as JSON.</summary>
    public required string Edits { get; set; }

    /// <summary>Gets or sets when it was last edited (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>Gets or sets who last edited it: the user name.</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>Gets or sets the row's version; a save that names an older one is refused.</summary>
    public int Version { get; set; }
}
