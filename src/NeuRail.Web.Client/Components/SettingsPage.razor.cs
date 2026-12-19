using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The frame of a page from the settings menu, such as Security and Profile (owner decision Q17): its icon, title and
/// one-line description above its cards, in a column as wide as a form reads well.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>The page's icon, a MudBlazor icon.</summary>
    [Parameter]
    [EditorRequired]
    public string Icon { get; set; } = string.Empty;

    /// <summary>The page's title, its only <c>h1</c>.</summary>
    [Parameter]
    [EditorRequired]
    public string Title { get; set; } = string.Empty;

    /// <summary>What the page is for, in one line.</summary>
    [Parameter]
    [EditorRequired]
    public string Description { get; set; } = string.Empty;

    /// <summary>The page's cards.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }
}
