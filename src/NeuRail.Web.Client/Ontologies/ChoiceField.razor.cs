using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A labelled list of the panel.</summary>
public sealed partial class ChoiceField
{
    private int _again;
    private string? _problem;

    /// <summary>The field's id.</summary>
    [Parameter]
    [EditorRequired]
    public string Id { get; set; } = default!;

    /// <summary>What it is.</summary>
    [Parameter]
    [EditorRequired]
    public string Label { get; set; } = default!;

    /// <summary>What is chosen now.</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Makes the choice and says why it can't.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, Task<string?>> Commit { get; set; } = default!;

    /// <summary>Whether it can't be changed now.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Whether choosing does something and the list then goes back to its first line, such as "Add a detail…".</summary>
    [Parameter]
    public bool Resets { get; set; }

    /// <summary>The options.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    private async Task ChooseAsync(ChangeEventArgs args)
    {
        _problem = await Commit(args.Value as string ?? string.Empty);
        if (_problem is not null || Resets)
        {
            // The browser shows the choice already; a new list shows what holds.
            _again++;
        }
    }
}
