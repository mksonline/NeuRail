using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>The widgets a project uses, as icons named in their tooltips, then "+ N more" (Q10).</summary>
public sealed partial class WidgetIconList
{
    /// <summary>The widget types, in the order to show them.</summary>
    [Parameter]
    [EditorRequired]
    public IReadOnlyList<ProjectWidgetDto> Widgets { get; set; } = [];

    /// <summary>How many icons to show before "+ N more".</summary>
    [Parameter]
    public int Max { get; set; } = 3;
}
