using System.Globalization;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A project's files (R1.15), opened from the project settings menu: upload, list and delete. The file types and the
/// size limit come from the server (<see cref="INeuRailApi.GetLimitsAsync"/>). Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class ProjectFilesDialog : ApiPageBase
{
    /// <summary>The project whose files are shown.</summary>
    [Parameter]
    public Guid ProjectId { get; set; }

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private IReadOnlyList<StoredFileDto> Files { get; set; } = [];

    private LimitsDto? Limits { get; set; }

    private string Accept => string.Join(",", Limits?.UploadExtensions ?? []);

    private string UploadRules =>
        $"Files of type {string.Join(", ", Limits?.UploadExtensions ?? [])}, up to {SizeText(Limits?.UploadBytes ?? 0)}.";

    /// <summary>Opens the dialog for a project.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="projectName">The project's name, for the title.</param>
    /// <returns>A task that completes when the dialog is closed.</returns>
    public static async Task ShowAsync(IDialogService dialogs, Guid projectId, string projectName)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<ProjectFilesDialog> { { dialog => dialog.ProjectId, projectId } };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true, CloseButton = true };
        var reference = await dialogs.ShowAsync<ProjectFilesDialog>($"Files of {projectName}", parameters, options);
        await reference.Result;
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Files = await Api.GetFilesAsync(ProjectId, PageToken);
        Limits ??= await Api.GetLimitsAsync(PageToken);
    }

    /// <inheritdoc />
    protected override string MessageFor(ApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Status == 404 ? "This project or file no longer exists. Close this and reload the page." : exception.Message;
    }

    private static string SizeText(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
    };

    private void Close() => Dialog.Close();

    private async Task UploadAsync(InputFileChangeEventArgs args)
    {
        var file = args.File;
        var maxBytes = Limits!.UploadBytes;
        if (file.Size > maxBytes)
        {
            Error = $"The file is larger than {SizeText(maxBytes)}.";
            return;
        }

        await RunAsync(async () =>
        {
            await using var content = file.OpenReadStream(maxBytes, PageToken);
            await Api.UploadFileAsync(ProjectId, file.Name, content, PageToken);
            Files = await Api.GetFilesAsync(ProjectId, PageToken);
        });
    }

    private Task DeleteFileAsync(Guid fileId) => RunAsync(async () =>
    {
        await Api.DeleteFileAsync(ProjectId, fileId, PageToken);
        Files = await Api.GetFilesAsync(ProjectId, PageToken);
    });
}
