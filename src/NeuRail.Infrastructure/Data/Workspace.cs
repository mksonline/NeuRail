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
}
