using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The site's root address. It sends the user on to the Projects page, the landing page, so every visit shows one
/// address for it and the navigation marks Projects as the current section (Q10 design).
/// </summary>
public sealed partial class Home
{
    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    /// <inheritdoc />
    protected override void OnInitialized() => Navigation.NavigateTo("projects", replace: true);
}
