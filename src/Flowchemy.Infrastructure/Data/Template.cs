namespace Flowchemy.Infrastructure.Data;

/// <summary>
/// A workspace's own template, saved from a project with Save as template (R1.42): the project's workflows without
/// files, secrets or run history, ready to start a new project from the Marketplace.
/// </summary>
public sealed class Template : IWorkspaceOwned
{
    /// <summary>The longest title; the same as a project name.</summary>
    public const int MaxTitleLength = Project.MaxNameLength;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 500;

    /// <summary>The longest category; the same as a project's.</summary>
    public const int MaxCategoryLength = Project.MaxCategoryLength;

    /// <summary>The template id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The title, which also names the projects made from it.</summary>
    public required string Title { get; set; }

    /// <summary>An optional description.</summary>
    public string? Description { get; set; }

    /// <summary>An optional category, such as "Demos".</summary>
    public string? Category { get; set; }

    /// <summary>The project file (<c>docs/WORKFLOW_FORMAT.md</c>) the template makes projects from.</summary>
    public required string Document { get; set; }

    /// <summary>
    /// The widgets the Marketplace shows on the template's tile, as JSON, worked out once when it is saved so listing
    /// templates never reads their documents.
    /// </summary>
    public string Widgets { get; set; } = "[]";

    /// <summary>When the template was saved (UTC).</summary>
    public DateTime CreatedAt { get; set; }
}
