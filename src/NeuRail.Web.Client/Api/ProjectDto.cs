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

    /// <summary>The project's workflows, the main one first (R10.7): the editor opens any of them.</summary>
    public IReadOnlyList<ProjectWorkflowDto> Workflows { get; init; } = [];
}

/// <summary>One workflow of a project, as the editor's workflow list shows it.</summary>
/// <param name="Id">Its id within the project, such as <c>main</c>.</param>
/// <param name="Name">Its name.</param>
public sealed record ProjectWorkflowDto(string Id, string Name);

/// <summary>A new workflow of a project (<c>POST /api/v1/projects/{id}/workflows</c>).</summary>
/// <param name="Name">Its name, 1 to <see cref="MaxNameLength"/> characters.</param>
public sealed record WorkflowCreateDto(string Name)
{
    /// <summary>The longest name of a workflow.</summary>
    public const int MaxNameLength = 100;
}
