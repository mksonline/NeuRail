using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Runs a command when Ctrl (Cmd on a Mac) and a key are pressed anywhere on the page, instead of the browser's own
/// action, such as Ctrl+S for Save on the project page (demo step 8). Nothing runs while a dialog is open.
/// </summary>
public sealed class CommandShortcut : KeyboardShortcut
{
    private DotNetObjectReference<CommandShortcut>? _self;

    /// <summary>The command to run.</summary>
    [Parameter]
    [EditorRequired]
    public EventCallback OnPressed { get; set; }

    /// <summary>Whether Shift is pressed with it, such as Ctrl+Shift+Z for Redo.</summary>
    [Parameter]
    public bool Shift { get; set; }

    /// <summary>Whether the browser keeps the keys while someone types in a field, such as Ctrl+Z, which takes back the typing there.</summary>
    [Parameter]
    public bool LeavesTyping { get; set; }

    /// <summary>Runs the command; the keyboard module calls it.</summary>
    /// <returns>A task that completes when the command has run.</returns>
    [JSInvokable]
    public Task PressedAsync() => OnPressed.InvokeAsync();

    /// <inheritdoc />
    protected override ValueTask<IJSObjectReference> ListenAsync(IJSObjectReference module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _self ??= DotNetObjectReference.Create(this);
        return module.InvokeAsync<IJSObjectReference>("invokeOnShortcut", Key, _self, nameof(PressedAsync), Shift, LeavesTyping);
    }

    /// <inheritdoc />
    protected override ValueTask DisposeCoreAsync()
    {
        _self?.Dispose();
        _self = null;
        return ValueTask.CompletedTask;
    }
}
