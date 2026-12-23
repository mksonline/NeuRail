using NeuRail.Core.Ontology;

namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace ontology (DEC-069): a LinkML document that widgets refer to as <c>$onto:Name</c>, stored as the text the
/// user last saved, with the suggested baseline the introspectors drafted kept apart so the user's document stays
/// clean. <see cref="Version"/> is a concurrency token: two people saving at once get a conflict, not a silent overwrite.
/// </summary>
public sealed class OntologyRecord : IWorkspaceOwned
{
    /// <summary>The longest name; the name rule lives with the reference parser.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest user name kept in <see cref="UpdatedBy"/>.</summary>
    public const int MaxUpdatedByLength = 256;

    /// <summary>The largest picture stored, in characters.</summary>
    public const int MaxLayoutLength = 64 * 1024;

    /// <summary>The ontology id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name, unique in the workspace whatever its case (the column compares without case).</summary>
    public required string Name { get; set; }

    /// <summary>An optional description, not secret.</summary>
    public string? Description { get; set; }

    /// <summary>The format the user last saved, which the editor opens in.</summary>
    public OntologyFormat Format { get; set; } = OntologyFormat.Yaml;

    /// <summary>The document as the user last saved it, at most <see cref="OntologyLimits.MaxBytes"/>.</summary>
    public string Document { get; set; } = string.Empty;

    /// <summary>The suggested baseline as YAML, at most <see cref="OntologyLimits.MaxBytes"/>; <see langword="null"/> before the first suggestion.</summary>
    public string? Suggested { get; set; }

    /// <summary>When the suggested baseline was last refreshed (UTC).</summary>
    public DateTime? SuggestedAt { get; set; }

    /// <summary>Where the graph shows its things, as JSON with numbers and names only; <see langword="null"/> until someone moves one.</summary>
    public string? Layout { get; set; }

    /// <summary>
    /// The columns whose Confidential label went with a detail that was removed, as JSON, so a later save can't bring one
    /// back lower without a reason; <see langword="null"/> when there are none.
    /// </summary>
    public string? RemovedLabels { get; set; }

    /// <summary>When the ontology was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the ontology last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>Who last changed it: the user name, for the edit warning.</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>Goes up by one on every save; a save that names an older version is refused.</summary>
    public int Version { get; set; }
}
