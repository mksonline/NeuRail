using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The workspace's assistants (R1.36, DEC-030), laid out like the Projects page: tiles or a list, six to a page, search
/// (Ctrl+F), Add New, edit, Test and delete. An assistant is a saved model setup (a credential, a model, an optional role
/// with its dials and a system prompt) that an LLM Chat widget picks by name. The tiles or list choice is the same
/// preference as the Projects page's (DEC-028).
/// </summary>
public sealed partial class Assistants
{
    /// <summary>Assistants per page, as on the Projects page.</summary>
    public const int PageSize = Projects.PageSize;

    private const string Subtitle = "Ready-made model setups: a credential, a model, a role and a system prompt. An LLM Chat widget picks one by name.";

    /// <summary>The text that shows an assistant's role.</summary>
    /// <param name="assistant">The assistant.</param>
    /// <returns>The role's name, or "No role".</returns>
    public static string RoleText(AssistantDto assistant)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        return RoleCatalog.Find(assistant.Role)?.Name ?? "No role";
    }

    private static string DescriptionText(AssistantDto assistant) => assistant.Description ?? "No description";

    private async Task AddAsync()
    {
        if (await AssistantDialog.ShowAsync(Dialogs, "New assistant", "Create") is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    private async Task EditAsync(AssistantDto assistant)
    {
        if (await AssistantDialog.ShowAsync(Dialogs, "Edit assistant", "Save", assistant) is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    // The confirmation names the projects that still pick the assistant.
    private async Task DeleteAsync(AssistantDto assistant)
    {
        UsageDto? usage = null;
        await RunAsync(async () => usage = await Api.GetAssistantUsageAsync(assistant.Id, PageToken));
        if (usage is null)
        {
            return;
        }

        var use = usage.Projects.Count == 0
            ? "No saved project uses it."
            : $"These projects still pick it, and will stop working: {string.Join(", ", usage.Projects)}.";
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete assistant",
            Message = $"Delete \"{assistant.Name}\"? {use} This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer != true)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.DeleteAssistantAsync(assistant.Id, PageToken);
            await ReloadAsync();
        });
    }

    /// <inheritdoc />
    protected override Task<AssistantPageDto> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        Api.GetAssistantsAsync(search, page, PageSize, cancellationToken);
}
