using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The Security page (owner decision Q17, R1.43), from the settings menu: the username and the password, each in a
/// card with its own messages.
/// </summary>
public sealed partial class Security
{
    /// <summary>What changed before the page loaded again, such as <c>username</c>, to say so.</summary>
    [SupplyParameterFromQuery]
    public string? Changed { get; set; }

    private AccountDto? Account { get; set; }

    /// <inheritdoc />
    protected override async Task LoadAsync() => Account = await Api.GetAccountAsync(PageToken);
}
