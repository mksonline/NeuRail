using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Asks for a project's name, description and category: for Add New on the Projects page, and for renaming a project
/// there or on its own page. Open it with <see cref="ShowAsync"/>; <see cref="ConfirmDeleteAsync"/> asks before a
/// project is deleted from either page.
/// </summary>
public sealed partial class ProjectDialog
{
    /// <summary>The help under the category field for a project.</summary>
    public const string DefaultCategoryHelp = "Pick one in use or type a new one. Shown on the project's tile, and found by search.";

    /// <summary>The name the field starts with.</summary>
    [Parameter]
    public string InitialName { get; set; } = string.Empty;

    /// <summary>The description the field starts with.</summary>
    [Parameter]
    public string? InitialDescription { get; set; }

    /// <summary>The category the field starts with.</summary>
    [Parameter]
    public string? InitialCategory { get; set; }

    /// <summary>The text of the button that accepts, such as "Create" or "Save".</summary>
    [Parameter]
    public string SaveText { get; set; } = "Save";

    /// <summary>The longest description: 2000 for a project, 500 for a template (Save as template, R1.42).</summary>
    [Parameter]
    public int DescriptionMaxLength { get; set; } = 2000;

    /// <summary>The help under the category field; Save as template says where a template's category shows.</summary>
    [Parameter]
    public string CategoryHelp { get; set; } = DefaultCategoryHelp;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private string? Description { get; set; }

    private string? Category { get; set; }

    [Inject]
    private IServiceProvider Services { get; set; } = default!;

    // The categories in use, loaded once when the dialog opens; none when they can't be loaded.
    private IReadOnlyList<string> Categories { get; set; } = [];

    /// <summary>Whether the dialog asks for a name alone.</summary>
    [Parameter]
    public bool NameOnly { get; set; }

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title, such as "New project".</param>
    /// <param name="saveText">The text of the button that accepts.</param>
    /// <param name="current">The project's current values, when editing it.</param>
    /// <param name="descriptionMaxLength">The longest description.</param>
    /// <param name="categoryHelp">The help under the category field.</param>
    /// <param name="nameOnly">Whether it asks for a name alone, as for a new workflow of a project.</param>
    /// <returns>The trimmed values, blank ones as <see langword="null"/>, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<ProjectInputDto?> ShowAsync(
        IDialogService dialogs, string title, string saveText, ProjectInputDto? current = null, int descriptionMaxLength = 2000, string categoryHelp = DefaultCategoryHelp, bool nameOnly = false)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<ProjectDialog>
        {
            { dialog => dialog.InitialName, current?.Name ?? string.Empty },
            { dialog => dialog.InitialDescription, current?.Description },
            { dialog => dialog.InitialCategory, current?.Category },
            { dialog => dialog.SaveText, saveText },
            { dialog => dialog.DescriptionMaxLength, descriptionMaxLength },
            { dialog => dialog.CategoryHelp, categoryHelp },
            { dialog => dialog.NameOnly, nameOnly },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<ProjectDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: ProjectInputDto input } ? input : null;
    }

    /// <summary>Asks whether to delete a project with its workflows and files.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="name">The project's name.</param>
    /// <returns><see langword="true"/> when the user chose Delete.</returns>
    public static async Task<bool> ConfirmDeleteAsync(IDialogService dialogs, string name)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var answer = await dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete project",
            Message = $"Delete \"{name}\" with its workflows and files? This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        return answer == true;
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        Name = InitialName;
        Description = InitialDescription;
        Category = InitialCategory;
        if (Services.GetService(typeof(INeuRailApi)) is INeuRailApi api)
        {
            try
            {
                Categories = await api.GetProjectCategoriesAsync(CancellationToken.None);
            }
            catch (Exception exception) when (exception is HttpRequestException or ApiException or TaskCanceledException)
            {
                Categories = []; // suggestions are a help, not a need
            }
        }
    }

    private Task<IEnumerable<string>> SuggestAsync(string? text, CancellationToken cancellationToken) => Task.FromResult(
        string.IsNullOrWhiteSpace(text)
            ? Categories.AsEnumerable()
            : Categories.Where(category => category.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)));

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private void Cancel() => Dialog.Cancel();

    private void Submit() => Dialog.Close(DialogResult.Ok(new ProjectInputDto(Name.Trim(), Optional(Description), Optional(Category))));
}
