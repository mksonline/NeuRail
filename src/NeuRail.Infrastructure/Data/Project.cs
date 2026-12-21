namespace NeuRail.Infrastructure.Data;

/// <summary>A named container of workflows and uploaded files; the unit of import and export.</summary>
public sealed class Project : IWorkspaceOwned
{
    /// <summary>The longest project name (<c>docs/WORKFLOW_FORMAT.md</c> §3).</summary>
    public const int MaxNameLength = 100;

    /// <summary>The longest project description.</summary>
    public const int MaxDescriptionLength = 2000;

    /// <summary>The longest project category.</summary>
    public const int MaxCategoryLength = 50;

    /// <summary>The longest stored Configuration, as JSON.</summary>
    public const int MaxConfigurationLength = 64_000;

    /// <summary>The project id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The project name.</summary>
    public required string Name { get; set; }

    /// <summary>An optional description.</summary>
    public string? Description { get; set; }

    /// <summary>An optional category, such as "Demos", shown on the project's tile and matched by search (R1.13).</summary>
    public string? Category { get; set; }

    /// <summary>The project's Configuration (R1.24) as JSON (<see cref="Core.Model.ProjectConfiguration"/>), or none.</summary>
    public string? Configuration { get; set; }

    /// <summary>When the project was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the project or one of its workflows last changed (UTC); the project list sorts by it.</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>The id of the user who created the project (R4.9); none for a project from before actors were recorded.</summary>
    public string? CreatedBy { get; set; }

    /// <summary>The id of the user who last changed the project or one of its workflows (R4.9); none when unknown.</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>The project's workflows; every project has <c>main</c>.</summary>
    public ICollection<ProjectWorkflow> Workflows { get; } = [];

    /// <summary>The files uploaded to the project.</summary>
    public ICollection<StoredFile> Files { get; } = [];
}
