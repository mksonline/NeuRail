namespace NeuRail.Infrastructure.Data;

/// <summary>Owns projects, credentials and files. Each user has one in Iteration 1; teams come later.</summary>
public sealed class Workspace
{
    /// <summary>The longest workspace name.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The workspace id.</summary>
    public Guid Id { get; set; }

    /// <summary>The display name.</summary>
    public required string Name { get; set; }

    /// <summary>When the workspace was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Whether a model may write the queries a widget runs ("Allow queries the model writes", DEC-069); off by default,
    /// so only queries from templates run. Every query still passes QueryGuard and the ontology check.
    /// </summary>
    public bool AllowModelQueries { get; set; }
}
