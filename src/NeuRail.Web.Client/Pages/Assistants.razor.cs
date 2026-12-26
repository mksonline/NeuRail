using NeuRail.Core.Roles;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The workspace's assistants (R1.36, DEC-030), laid out like the Projects page: tiles or a list, six to a page, search
/// (Ctrl+F), Add New, edit, Test and delete. An assistant is the AI (R10.2, DEC-171): a provider, where it is, the
/// models it offers and the credential it sends, with an optional saved setup (a role with its dials and a system
/// prompt). Widgets pick one by name. The tiles or list choice is the same preference as the Projects page's (DEC-028).
/// </summary>
public sealed partial class Assistants
{
    /// <summary>Assistants per page, as on the Projects page.</summary>
    public const int PageSize = Projects.PageSize;

    private const string Subtitle = "The AIs this workspace can use: a provider, where it is, its models and the credential it sends. Widgets pick one by name.";

    /// <summary>The text that shows an assistant's role.</summary>
    /// <param name="assistant">The assistant.</param>
    /// <returns>The role's name, or "No role".</returns>
    public static string RoleText(AssistantDto assistant)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        return RoleCatalog.Find(assistant.Role)?.Name ?? "No role";
    }

    private static string DescriptionText(AssistantDto assistant) => assistant.Description ?? "No description";

    // The default model, and how many more it offers.
    private static string ModelText(AssistantDto assistant) => assistant.Models.Count switch
    {
        0 => "No model listed",
        1 => assistant.Model,
        var count => $"{assistant.Model} +{count - 1}",
    };

    // Where it is, and the credential it sends there.
    private static string Via(AssistantDto assistant)
    {
        // A provider without an address, such as Echo, is on this server.
        var where = assistant.Settings.TryGetValue("baseUrl", out var url) && !string.IsNullOrWhiteSpace(url) ? $"at {url}" : $"{assistant.Provider}, on this server";
        return assistant.Credential is { } credential ? $"{where} with {credential}" : where;
    }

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
