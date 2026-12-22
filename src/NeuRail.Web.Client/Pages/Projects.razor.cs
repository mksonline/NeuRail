using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The landing page (R1.13, Q10, the owner's Figma design): projects as coloured tiles or a list, six to a page, with
/// search over name, description and category (Ctrl+F), Add New, rename and delete. The view is the user's preference
/// (DEC-028).
/// </summary>
public sealed partial class Projects
{
    /// <summary>How many tile colours there are (<see cref="ListPage.AccentCount"/>).</summary>
    public const int AccentCount = ListPage.AccentCount;

    /// <summary>Projects per page: at most six, as the owner's design shows (Q12).</summary>
    public const int PageSize = 6;

    /// <summary>The tile colour of a project: stable, and spread over <see cref="AccentCount"/> colours.</summary>
    /// <param name="project">The project.</param>
    /// <returns>A number from 0 to <see cref="AccentCount"/> − 1.</returns>
    public static int AccentOf(ProjectDto project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return ListPage.AccentOf(project.Id);
    }

    private async Task AddAsync()
    {
        if (await ProjectDialog.ShowAsync(Dialogs, "New project", "Create") is not { } input)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var project = await Api.CreateProjectAsync(input, PageToken);
            Navigation.NavigateTo($"projects/{project.Id}");
        });
    }

    private async Task RenameAsync(ProjectDto project)
    {
        if (await ProjectDialog.ShowAsync(Dialogs, "Edit project", "Save", new ProjectInputDto(project.Name, project.Description, project.Category)) is not { } input)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.UpdateProjectAsync(project.Id, input, PageToken);
            await ReloadAsync();
        });
    }

    private async Task DeleteAsync(ProjectDto project)
    {
        if (!await ProjectDialog.ConfirmDeleteAsync(Dialogs, project.Name))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.DeleteProjectAsync(project.Id, PageToken);
            await ReloadAsync();
        });
    }

    /// <inheritdoc />
    protected override Task<ProjectPageDto> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        Api.GetProjectsAsync(search, page, PageSize, cancellationToken);

    /// <summary>Who did something, as the lists show it (R4.11): the user's name, or "unknown" for a row from before actors were recorded.</summary>
    /// <param name="userName">The user's name, or <see langword="null"/>.</param>
    /// <returns>The name, or <c>unknown</c>.</returns>
    public static string Who(string? userName) => string.IsNullOrWhiteSpace(userName) ? "unknown" : userName;
}
