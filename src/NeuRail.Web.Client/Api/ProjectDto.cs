namespace NeuRail.Web.Client.Api;

/// <summary>A project as the API returns it.</summary>
/// <param name="Id">The project id.</param>
/// <param name="Name">The project name.</param>
/// <param name="Description">An optional description.</param>
/// <param name="CreatedAt">When it was created (UTC).</param>
/// <param name="UpdatedAt">When it last changed (UTC).</param>
/// <param name="Widgets">The widget types its workflows use, each once, in the order they first appear (DEC-029).</param>
/// <param name="Category">An optional category, shown on the project's tile (R1.13).</param>
/// <param name="Configuration">The project's Configuration (R1.24), or none.</param>
public sealed record ProjectDto(
    Guid Id,
    string Name,
    string? Description,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<ProjectWidgetDto> Widgets,
    string? Category = null,
    NeuRail.Core.Model.ProjectConfiguration? Configuration = null)
{
    /// <summary>The user name of who last updated it (R4.11), or <see langword="null"/> when unknown, as for a project from before actors were recorded.</summary>
    public string? UpdatedBy { get; init; }
}
