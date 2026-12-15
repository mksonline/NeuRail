using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A widget's icon on a disc tinted with the <c>--accent</c> colour it inherits: the project tiles, the widget panel and the cards all draw
/// widget icons this way. The icon takes the accent mixed with the theme's text colour, so it is darker on the light
/// theme and lighter on the dark theme and stays readable on both.
/// </summary>
public sealed partial class WidgetGlyph
{
    /// <summary>The Material icon name the widget declares, such as <c>SmartToy</c>.</summary>
    [Parameter]
    public string? Icon { get; set; }

    /// <summary>The icon's tooltip, such as the widget's name; null for none.</summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>Extra CSS classes.</summary>
    [Parameter]
    public string? Class { get; set; }
}
