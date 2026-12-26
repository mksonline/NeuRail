using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The Credentials page: the workspace's vault (R1.39, R10.1, DEC-171), laid out like the Projects page: tiles or a
/// list, six to a page, search over name and description (Ctrl+F), Add New, edit (the description, the hosts, or a new
/// value) and delete. A credential is a name, a secret, the hosts it may go to and its limits; its value never reaches
/// the browser after it is typed: the page only says when it was set. An assistant picks one by name, and each tile
/// shows the reference to write in a widget property that sends it to a server, <c>$api:Name</c>. The database
/// connections follow below (<see cref="DatabaseConnections"/>). The tiles or list choice is the same preference as the
/// Projects page's (DEC-028).
/// </summary>
public sealed partial class ApiKeys
{
    /// <summary>Keys per page, as on the Projects page.</summary>
    public const int PageSize = Projects.PageSize;

    private const string Subtitle = "The vault: each secret is encrypted on the server, goes only to the hosts you list, and is never shown again. An assistant picks one by name; a widget field that sends one to a server writes $api:Name.";

    // A fixed mask: its length says nothing about the value's.
    private const string Mask = "••••••••••••";

    /// <summary>The reference to write in a widget property, such as <c>$api:OpenAIKey</c>.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The reference.</returns>
    public static string Reference(ApiKeyDto key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return ReferenceSyntax.ApiKey.Reference(key.Name);
    }

    private static string DescriptionText(ApiKeyDto key) => key.Description ?? "No description";

    // A key saved before host binding (M6) has no hosts, and runs refuse it until it gets some (the owner, 2026-12-11).
    private static bool IsUnbound(ApiKeyDto key) => string.IsNullOrWhiteSpace(key.Hosts);

    // Where the key may go and how often (R1.51), or null when it has neither hosts nor limits.
    private static string? Bounds(ApiKeyDto key)
    {
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(key.Hosts))
        {
            parts.Add("Only to " + string.Join(", ", key.Hosts.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        }

        if (key.RequestsPerMinute is { } minute)
        {
            parts.Add($"{minute} a minute");
        }

        if (key.RequestsPerMonth is { } month)
        {
            parts.Add($"{key.UsesThisMonth} of {month} this month");
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private async Task AddAsync()
    {
        if (await ApiKeyDialog.ShowAsync(Dialogs, "New credential", "Create") is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    private async Task EditAsync(ApiKeyDto key)
    {
        if (await ApiKeyDialog.ShowAsync(Dialogs, "Edit credential", "Save", key) is not null)
        {
            await RunAsync(ReloadAsync);
        }
    }

    // The confirmation names the projects whose saved workflows still refer to the key (section K), and the assistants that use it.
    private async Task DeleteAsync(ApiKeyDto key)
    {
        UsageDto? usage = null;
        await RunAsync(async () => usage = await Api.GetApiKeyUsageAsync(key.Id, PageToken));
        var also = usage?.Assistants is { Count: > 0 } assistants
            ? $"{(assistants.Count == 1 ? "The assistant" : "The assistants")} {string.Join(", ", assistants)} {(assistants.Count == 1 ? "uses" : "use")} it and will stop working."
            : null;
        if (usage is null || !await ReferenceDelete.ConfirmAsync(Dialogs, ReferenceSyntax.ApiKey, key.Name, usage.Projects, also, "credential"))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await Api.DeleteApiKeyAsync(key.Id, PageToken);
            await ReloadAsync();
        });
    }

    /// <inheritdoc />
    protected override Task<ApiKeyPageDto> FetchAsync(string search, int page, CancellationToken cancellationToken) =>
        Api.GetApiKeysAsync(search, page, PageSize, cancellationToken);
}
