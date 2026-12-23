namespace NeuRail.Infrastructure.Data;

/// <summary>
/// What NeuRail found out by itself about one table or view, file or sheet (the generated layer, DEC-132): its columns and
/// the tags their values earned. It holds names, types and tags, never a value, a row or a connection string.
/// </summary>
public sealed class SourceDescription : IWorkspaceOwned
{
    /// <summary>The longest source, table and object name kept; a longer one is never described.</summary>
    public const int MaxNameLength = 1024;

    /// <summary>The most descriptions of a workspace; the least recently used go first.</summary>
    public const int MaxPerWorkspace = 2_000;

    /// <summary>Gets or sets the row id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>Gets or sets the source, written the one way labels are found by (<c>OntologyTableKey.Source</c>).</summary>
    public required string Source { get; set; }

    /// <summary>Gets or sets the table without its schema, or the file's path, written the one way labels are found by.</summary>
    public required string Table { get; set; }

    /// <summary>Gets or sets which object of the source this is: the table's own name with its schema, or the file's path with its sheet.</summary>
    public required string Object { get; set; }

    /// <summary>Gets or sets the source as people write it: a credential's name, or a store's reference.</summary>
    public required string SourceName { get; set; }

    /// <summary>Gets or sets the object's name as its source writes it, with its schema or its sheet.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the columns in order, as JSON.</summary>
    public required string Columns { get; set; }

    /// <summary>Gets or sets the names of the columns whose values looked sensitive, as JSON; also of columns that went away.</summary>
    public required string ValueTags { get; set; }

    /// <summary>Gets or sets the hash of the structure; another one means the source changed.</summary>
    public required string Fingerprint { get; set; }

    /// <summary>Gets or sets the hash of the column names the last whole read gave; <see langword="null"/> until one ran on this structure.</summary>
    public string? ReadHash { get; set; }

    /// <summary>Gets or sets when the structure was described (UTC).</summary>
    public DateTime DescribedAt { get; set; }

    /// <summary>Gets or sets when values were first looked at (UTC); <see langword="null"/> when only the structure was read.</summary>
    public DateTime? ValuesSeenAt { get; set; }

    /// <summary>Gets or sets when it was last used (UTC), to the day.</summary>
    public DateTime UsedAt { get; set; }

    /// <summary>Gets or sets the row's version, so two makers can't undo each other's tags.</summary>
    public int Version { get; set; }
}
