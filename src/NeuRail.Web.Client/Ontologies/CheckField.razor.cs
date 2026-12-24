using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A labelled tick box of the panel. It shows what the ontology says, also when a change wasn't made.</summary>
public sealed partial class CheckField
{
    private int _again;

    /// <summary>The box's id.</summary>
    [Parameter]
    [EditorRequired]
    public string Id { get; set; } = default!;

    /// <summary>What a tick means.</summary>
    [Parameter]
    [EditorRequired]
    public string Label { get; set; } = default!;

    /// <summary>Whether it is ticked.</summary>
    [Parameter]
    public bool Value { get; set; }

    /// <summary>Makes the change and says whether it was made.</summary>
    [Parameter]
    [EditorRequired]
    public Func<bool, Task<bool>> Commit { get; set; } = default!;

    /// <summary>Whether it can't be changed now.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>The id of what says why it can't be changed; <see langword="null"/> for nothing.</summary>
    [Parameter]
    public string? DescribedBy { get; set; }

    private async Task ChangeAsync(ChangeEventArgs args)
    {
        if (!await Commit(args.Value is true))
        {
            // The browser has ticked it already; a new box shows what holds.
            _again++;
        }
    }
}
