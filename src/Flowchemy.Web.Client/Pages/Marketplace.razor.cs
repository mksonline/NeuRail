using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Components;
using MudBlazor;

namespace Flowchemy.Web.Client.Pages;

/// <summary>
/// The Marketplace (R1.42): Flowchemy's starter templates and the workspace's own, saved with Save as template, with
/// search, a category filter, tiles or a list like Projects; Use makes a new project from a template and opens it, and
/// the workspace's own templates can be deleted. Sharing templates between installs is out of scope.
/// </summary>
public sealed partial class Marketplace
{
    /// <summary>Templates per page, as on the Projects page.</summary>
    public const int PageSize = 6;

    private string? _category;

    [Microsoft.AspNetCore.Components.Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    /// <summary>The tile colour of a template: stable for its id.</summary>
    /// <param name="template">The template.</param>
    /// <returns>A number from 0 to <see cref="ListPage.AccentCount"/> − 1.</returns>
    public static int AccentOf(TemplateDto template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return Guid.TryParse(template.Id, out var id) ? ListPage.AccentOf(id) : template.Id.Sum(character => character) % ListPage.AccentCount;
    }

    /// <summary>Cuts a page from the templates that match, after the category filter.</summary>
    /// <param name="templates">The templates that match the search.</param>
    /// <param name="category">The category chosen, or <see langword="null"/>.</param>
    /// <param name="page">The page wanted, counted from 1.</param>
    /// <returns>The page; a page past the end gives the last one.</returns>
    public static TemplatePage PageOf(IReadOnlyList<TemplateDto> templates, string? category, int page)
    {
        ArgumentNullException.ThrowIfNull(templates);
        var categories = templates.Select(template => template.Category).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var matches = category is null ? templates : [.. templates.Where(template => string.Equals(template.Category, category, StringComparison.OrdinalIgnoreCase))];
        var last = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
        var served = Math.Clamp(page, 1, last);
        return new TemplatePage([.. matches.Skip((served - 1) * PageSize).Take(PageSize)], matches.Count, served, PageSize, categories);
    }

    /// <inheritdoc />
    protected override async Task<TemplatePage> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        PageOf(await Api.GetTemplatesAsync(search, null, cancellationToken), _category, page);

    private Task FilterCategoryAsync(string? category)
    {
        _category = string.IsNullOrEmpty(category) ? null : category;
        return SearchAsync(SearchText);
    }

    private Task UseAsync(TemplateDto template) => RunAsync(async () =>
    {
        var result = await Api.UseTemplateAsync(template.Id, PageToken);
        if (result.Project is not { } project)
        {
            Error = result.Issues.FirstOrDefault()?.Message ?? "The template couldn't make a project.";
            return;
        }

        var toSet = result.Issues.Count;
        Snackbar.Add(
            toSet == 0 ? $"Created \"{project.Name}\"." : $"Created \"{project.Name}\". Press Check to see the {(toSet == 1 ? "setting" : "settings")} to fill in.",
            toSet == 0 ? Severity.Success : Severity.Info);
        Navigation.NavigateTo($"projects/{project.Id}");
    });

    private async Task DeleteAsync(TemplateDto template)
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete template",
            Message = $"Delete the template \"{template.Title}\"? Projects made from it stay. This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer == true && Guid.TryParse(template.Id, out var id))
        {
            await RunAsync(async () =>
            {
                await Api.DeleteTemplateAsync(id, PageToken);
                await ReloadAsync();
            });
        }
    }
}
