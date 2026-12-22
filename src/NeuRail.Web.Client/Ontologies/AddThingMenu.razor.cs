using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>What a new thing is made from.</summary>
public enum AddThingKind
{
    /// <summary>A table or file NeuRail found.</summary>
    Table,

    /// <summary>The different values of a column of a thing on the map.</summary>
    Column,

    /// <summary>Nothing yet.</summary>
    Blank,

    /// <summary>A source NeuRail hasn't read.</summary>
    Source,
}

/// <summary>The graph's Add thing menu.</summary>
public sealed partial class AddThingMenu
{
    private ElementReference _first;

    /// <summary>Where it shows, as a style.</summary>
    [Parameter]
    public string? Style { get; set; }

    /// <summary>Raised with what someone picks.</summary>
    [Parameter]
    public EventCallback<AddThingKind> Picked { get; set; }

    /// <summary>Raised when someone closes it without picking.</summary>
    [Parameter]
    public EventCallback Closed { get; set; }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await _first.FocusAsync(preventScroll: true);
        }
    }

    private Task KeyAsync(KeyboardEventArgs args) => args.Key == "Escape" ? Closed.InvokeAsync() : Task.CompletedTask;
}
