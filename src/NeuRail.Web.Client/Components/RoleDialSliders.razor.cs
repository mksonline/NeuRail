using System.Globalization;
using NeuRail.Core.Roles;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Sliders for a role's dials (R1.37), from <see cref="RoleDial.MinLevel"/> to <see cref="RoleDial.MaxLevel"/>: used by
/// the Assistant dialog and by the Role Dials property editor. A dial without a level shows
/// <see cref="RoleDial.DefaultLevel"/>.
/// </summary>
public sealed partial class RoleDialSliders
{
    /// <summary>The role whose dials show; none shows nothing.</summary>
    [Parameter]
    public Role? Role { get; set; }

    /// <summary>The levels by dial id, as text.</summary>
    [Parameter]
    public IReadOnlyDictionary<string, string>? Levels { get; set; }

    /// <summary>Called with all the levels when a slider moves.</summary>
    [Parameter]
    public EventCallback<IReadOnlyDictionary<string, string>> LevelsChanged { get; set; }

    /// <summary>Whether the sliders are read-only.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>The start of each slider's id, such as <c>assistant-dials</c>.</summary>
    [Parameter]
    public string IdPrefix { get; set; } = "role-dials";

    private int Level(RoleDial dial) => dial.LevelFrom(Levels);

    private Task SetAsync(RoleDial dial, int level)
    {
        var levels = Role!.Dials.ToDictionary(item => item.Id, item => Level(item).ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
        levels[dial.Id] = level.ToString(CultureInfo.InvariantCulture);
        return LevelsChanged.InvokeAsync(levels);
    }
}
