using Flowchemy.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Flowchemy.Web.Client.Components;

/// <summary>
/// The confirmation the first time a project runs a tool, and again after the tool changes (DEC-033): it shows each
/// tool's script, network permission and API keys. Use <see cref="ConfirmAsync"/>.
/// </summary>
public sealed partial class ToolConfirmDialog
{
    /// <summary>The tools to confirm.</summary>
    [Parameter]
    public IReadOnlyList<ToolDto> Tools { get; set; } = [];

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    /// <summary>Asks the user to confirm the tools a project hasn't confirmed, and saves the confirmation.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="api">The API client.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="names">The tools the workflow names.</param>
    /// <param name="cancellationToken">Cancels the calls.</param>
    /// <returns>Whether tools were confirmed, so the run can start again.</returns>
    public static async Task<bool> ConfirmAsync(IDialogService dialogs, IFlowchemyApi api, Guid projectId, IReadOnlyList<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(api);
        try
        {
            var pending = names.Count == 0 ? [] : await api.GetPendingToolsAsync(projectId, names, cancellationToken);
            if (pending.Count == 0)
            {
                return false;
            }

            var parameters = new DialogParameters<ToolConfirmDialog> { { dialog => dialog.Tools, pending } };
            var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseOnEscapeKey = true };
            var reference = await dialogs.ShowAsync<ToolConfirmDialog>("Confirm tools", parameters, options);
            if (await reference.Result is not { Canceled: false })
            {
                return false;
            }

            await api.ConfirmToolsAsync(projectId, [.. pending.Select(tool => new ToolConfirmationItemDto(tool.Id, tool.ScriptHash))], cancellationToken);
            return true;
        }
        catch (ApiException)
        {
            // The run's issues already say what is wrong; a failed confirmation leaves them there.
            return false;
        }
    }

    private void Cancel() => Dialog.Cancel();

    private void Confirm() => Dialog.Close(DialogResult.Ok(true));
}
