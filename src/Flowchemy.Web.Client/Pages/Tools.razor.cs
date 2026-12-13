using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Components;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Flowchemy.Web.Client.Pages;

/// <summary>
/// The workspace's tools (R1.37, Q14, DEC-033): every member reads them, because a project confirms a tool after reading
/// its script; the administrator adds, edits, deletes and test-runs them. The page says when tools are off, when the
/// server can't isolate them from the network and which interpreters it has.
/// </summary>
public sealed partial class Tools
{
    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    private IReadOnlyList<ToolDto>? Items { get; set; }

    private ToolsStatusDto? Status { get; set; }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Status = await Api.GetToolsStatusAsync(PageToken);
        Items = await Api.GetToolsAsync(PageToken);
    }

    private static string Ports(ToolDto tool) =>
        $"In: {(tool.Inputs.Count == 0 ? "nothing" : string.Join(", ", tool.Inputs.Select(port => port.Name)))} · Out: {(tool.Outputs.Count == 0 ? "nothing" : string.Join(", ", tool.Outputs.Select(port => port.Name)))}";

    private async Task AddAsync()
    {
        if (await ToolDialog.ShowAsync(Dialogs, "New tool", null, Status!) is not null)
        {
            await RunAsync(LoadAsync);
        }
    }

    private async Task OpenAsync(ToolDto tool)
    {
        if (await ToolDialog.ShowAsync(Dialogs, Status?.IsAdministrator == true ? $"Edit {tool.Name}" : tool.Name, tool, Status!) is not null)
        {
            await RunAsync(LoadAsync);
        }
    }

    private async Task DeleteAsync(ToolDto tool)
    {
        UsageDto? usage = null;
        await RunAsync(async () => usage = await Api.GetToolUsageAsync(tool.Id, PageToken));
        if (usage is null)
        {
            return;
        }

        var used = usage.Projects.Count == 0 ? "No project runs it." : $"These projects run it, and their Run Tool widgets will fail: {string.Join(", ", usage.Projects)}.";
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete tool",
            Message = $"Delete \"{tool.Name}\"? {used} This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer == true)
        {
            await RunAsync(async () =>
            {
                await Api.DeleteToolAsync(tool.Id, PageToken);
                await LoadAsync();
            });
        }
    }
}
