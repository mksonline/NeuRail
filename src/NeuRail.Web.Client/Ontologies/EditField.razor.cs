using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace NeuRail.Web.Client.Ontologies;

/// <summary>A labelled text field of the panel, which makes its change when it is left or Enter is pressed.</summary>
public sealed partial class EditField
{
    private ElementReference _input;
    private string? _from;
    private string _text = string.Empty;
    private string? _problem;

    /// <summary>The field's id.</summary>
    [Parameter]
    [EditorRequired]
    public string Id { get; set; } = default!;

    /// <summary>What it is, in the user's words.</summary>
    [Parameter]
    [EditorRequired]
    public string Label { get; set; } = default!;

    /// <summary>The value in the ontology.</summary>
    [Parameter]
    public string? Value { get; set; }

    /// <summary>Makes the change and says why it can't; the text comes without the spaces around it.</summary>
    [Parameter]
    [EditorRequired]
    public Func<string, Task<string?>> Commit { get; set; } = default!;

    /// <summary>Raised with each letter typed, and with <see langword="null"/> when the typing is over.</summary>
    [Parameter]
    public EventCallback<string?> Typed { get; set; }

    /// <summary>A line under the field.</summary>
    [Parameter]
    public string? Help { get; set; }

    /// <summary>What shows while it is empty.</summary>
    [Parameter]
    public string? Placeholder { get; set; }

    /// <summary>The longest text it takes.</summary>
    [Parameter]
    public int MaxLength { get; set; } = 200;

    /// <summary>Whether it can't be changed now.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Whether it takes the focus when it first shows.</summary>
    [Parameter]
    public bool TakesFocus { get; set; }

    // With nothing half-typed in it, Ctrl+Z means the ontology's Undo and not the field's.
    private bool IsSettled => _text == (Value ?? string.Empty);

    private string? Described => _problem is not null ? $"{Id}-problem" : Help is not null ? $"{Id}-help" : null;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_from != (Value ?? string.Empty))
        {
            _from = Value ?? string.Empty;
            (_text, _problem) = (_from, null);
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && TakesFocus)
        {
            await _input.FocusAsync();
        }
    }

    private Task TypeAsync(ChangeEventArgs args)
    {
        _text = args.Value as string ?? string.Empty;
        return Typed.InvokeAsync(_text);
    }

    private async Task CommitAsync(ChangeEventArgs args)
    {
        _text = args.Value as string ?? string.Empty;
        var text = _text.Trim();
        _problem = text == (Value ?? string.Empty) ? null : await Commit(text);
        if (_problem is null)
        {
            // What was typed may be written another way ("cost centre" as cost_centre), or change nothing.
            _text = Value ?? string.Empty;
        }

        await Typed.InvokeAsync(null);
    }

    private Task KeyAsync(KeyboardEventArgs args)
    {
        if (args.Key != "Escape")
        {
            return Task.CompletedTask;
        }

        (_text, _problem) = (Value ?? string.Empty, null);
        return Typed.InvokeAsync(null);
    }
}
