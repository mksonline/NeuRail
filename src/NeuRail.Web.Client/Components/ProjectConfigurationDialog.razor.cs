using NeuRail.Core.Model;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A project's Configuration (R1.24): the default assistant new LLM Chat widgets start with, the time each widget may
/// take, the variables its workflows share (R9.8), and the credentials, assistants and document stores the project may use (all, by default). The server checks
/// them before every run (FCH5007). Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class ProjectConfigurationDialog : ApiPageBase
{
    /// <summary>The project.</summary>
    [Parameter, EditorRequired]
    public ProjectDto Project { get; set; } = default!;

    /// <summary>The workspace's credentials.</summary>
    [Parameter]
    public IReadOnlyList<string> AllCredentials { get; set; } = [];

    /// <summary>The workspace's assistants.</summary>
    [Parameter]
    public IReadOnlyList<string> AllAssistants { get; set; } = [];

    /// <summary>The workspace's document stores.</summary>
    [Parameter]
    public IReadOnlyList<string> AllStores { get; set; } = [];

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string? DefaultAssistant { get; set; }

    private int? WidgetTimeoutSeconds { get; set; }

    private IReadOnlyList<string>? Credentials { get; set; }

    private IReadOnlyList<string>? Assistants { get; set; }

    private IReadOnlyList<string>? Stores { get; set; }

    private IReadOnlyList<ProjectVariable> Variables { get; set; } = [];

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="project">The project.</param>
    /// <param name="credentials">The workspace's credentials.</param>
    /// <param name="assistants">The workspace's assistants.</param>
    /// <param name="stores">The workspace's document stores.</param>
    /// <returns>The project as saved, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<ProjectDto?> ShowAsync(
        IDialogService dialogs, ProjectDto project, IReadOnlyList<string> credentials, IReadOnlyList<string> assistants, IReadOnlyList<string> stores)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(project);
        var parameters = new DialogParameters<ProjectConfigurationDialog>
        {
            { dialog => dialog.Project, project },
            { dialog => dialog.AllCredentials, Sorted(credentials) },
            { dialog => dialog.AllAssistants, Sorted(assistants) },
            { dialog => dialog.AllStores, Sorted(stores) },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<ProjectConfigurationDialog>($"Configuration of {project.Name}", parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: ProjectDto saved } ? saved : null;
    }

    /// <summary>The names to list: all of them, plus a chosen one that no longer exists, so the field still shows it.</summary>
    /// <param name="names">The workspace's names.</param>
    /// <param name="chosen">The chosen name, if any.</param>
    /// <returns>The names to list.</returns>
    public static IEnumerable<string> Listed(IReadOnlyList<string> names, string? chosen) =>
        chosen is { Length: > 0 } && !names.Contains(chosen, StringComparer.OrdinalIgnoreCase) ? [.. names, chosen] : names;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        var configuration = Project.Configuration ?? new ProjectConfiguration();
        DefaultAssistant = configuration.DefaultAssistant;
        WidgetTimeoutSeconds = configuration.WidgetTimeoutSeconds;
        Credentials = configuration.Credentials;
        Assistants = configuration.Assistants;
        Stores = configuration.Stores;
        Variables = configuration.Variables ?? [];
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private static IReadOnlyList<string> Sorted(IEnumerable<string> names) => [.. names.Order(StringComparer.OrdinalIgnoreCase)];

    private void Cancel() => Dialog.Cancel();

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var configuration = new ProjectConfiguration
            {
                DefaultAssistant = string.IsNullOrWhiteSpace(DefaultAssistant) ? null : DefaultAssistant,
                WidgetTimeoutSeconds = WidgetTimeoutSeconds,
                Credentials = Credentials,
                Assistants = Assistants,
                Stores = Stores,
                Variables = Variables.Count == 0 ? null : Variables,
            };
            Dialog.Close(DialogResult.Ok(await Api.ConfigureProjectAsync(Project.Id, configuration, PageToken)));
        },
        "defaultAssistant",
        "widgetTimeoutSeconds",
        "credentials",
        "assistants",
        "stores",
        "variables");
}
