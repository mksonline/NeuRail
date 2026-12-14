using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// An input that takes several links, on its card (R1.48): its entries in order (each named input with its link, then
/// each unnamed link), reordered by dragging or with the arrow; "+ input" to add a named input; and Combine and If a
/// source fails, as Auto chips in Designer view or as choices in Expert view.
/// </summary>
public sealed partial class MultiInput
{
    private ElementReference _nameInput;
    private bool _adding;
    private bool _focusName;
    private string _name = string.Empty;
    private string? _error;
    private int? _dragged;
    private int? _over;

    /// <summary>The widget.</summary>
    [Parameter]
    [EditorRequired]
    public EditorNode Node { get; set; } = default!;

    /// <summary>The input port, which takes several links.</summary>
    [Parameter]
    [EditorRequired]
    public PortDescriptor Port { get; set; } = default!;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    private IReadOnlyList<InputEntry> Entries => Session.Model.EntriesOf(Node.Id, Port.Id);

    private InputSettings Settings => Node.Inputs.GetValueOrDefault(Port.Id) ?? new InputSettings();

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusName)
        {
            _focusName = false;
            await _nameInput.FocusAsync();
        }
    }

    private static string Describe(InputEntry entry) => entry.Name ?? "this link";

    private string EntryClass(int index) => (_over == index && _dragged is not null && _dragged != index) ? "entry drop-target" : "entry";

    private string Source(EditorLink link) =>
        Session.Model.Find(link.From.WidgetId) is { } source ? source.DisplayName : link.From.WidgetId;

    private void StartDrag(int index) => _dragged = index;

    private void EndDrag()
    {
        _dragged = null;
        _over = null;
    }

    private void Drop(int index)
    {
        if (_dragged is { } from)
        {
            Session.Model.MoveEntry(Node.Id, Port.Id, from, index);
        }

        EndDrag();
    }

    private void Move(int from, int to) => Session.Model.MoveEntry(Node.Id, Port.Id, from, to);

    private void RemoveName(string name) => Session.Model.RemoveNamedInput(Node.Id, Port.Id, name);

    private void StartAdding()
    {
        _adding = true;
        _focusName = true;
        _error = null;
        _name = string.Empty;
    }

    private void StopAdding()
    {
        _adding = false;
        _error = null;
    }

    private void AddName()
    {
        _error = Session.Model.AddNamedInput(Node.Id, Port.Id, _name.Trim());
        if (_error is null)
        {
            StopAdding();
        }
    }

    private void NameKey(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            AddName();
        }
        else if (args.Key == "Escape")
        {
            StopAdding();
        }
    }
}
