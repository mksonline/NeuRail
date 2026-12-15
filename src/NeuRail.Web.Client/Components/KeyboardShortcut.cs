using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A shortcut with Ctrl (Cmd on a Mac) and a key, pressed anywhere on the page. It renders nothing and listens only
/// while it is on the page and running in the browser; the listening is done by the app's small keyboard module
/// (<c>js/shortcuts.js</c>, DEC-035). <see cref="Key"/> is read once, when it starts listening.
/// </summary>
public abstract class KeyboardShortcut : ComponentBase, IAsyncDisposable
{
    /// <summary>The address of the keyboard module, relative to the app.</summary>
    public const string ModulePath = "./js/shortcuts.js";

    private IJSObjectReference? _module;
    private IJSObjectReference? _listener;
    private bool _disposed;

    /// <summary>The key pressed with Ctrl, such as <c>f</c>.</summary>
    [Parameter]
    public string Key { get; set; } = "f";

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    /// <summary>Stops listening, now or, if the module is still starting, as soon as it has started.</summary>
    /// <returns>A task that completes when the listener is removed.</returns>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await ReleaseAsync();
        await DisposeCoreAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Starts the listener in the keyboard module.</summary>
    /// <param name="module">The keyboard module.</param>
    /// <returns>The listener, which has a <c>dispose</c> function.</returns>
    protected abstract ValueTask<IJSObjectReference> ListenAsync(IJSObjectReference module);

    /// <summary>Releases what a derived shortcut holds, after the listener is removed; nothing by default.</summary>
    /// <returns>A task that completes when done.</returns>
    protected virtual ValueTask DisposeCoreAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || !RendererInfo.IsInteractive)
        {
            return;
        }

        _module = await JS.InvokeAsync<IJSObjectReference>("import", ModulePath);
        _listener = await ListenAsync(_module);
        if (_disposed)
        {
            // The page went away while the module started, so nothing removed the listener it has just added.
            await ReleaseAsync();
        }
    }

    // Removes the listener and lets go of the module; each is released once, however often this runs.
    private async Task ReleaseAsync()
    {
        var listener = _listener;
        var module = _module;
        _listener = null;
        _module = null;
        try
        {
            if (listener is not null)
            {
                await listener.InvokeVoidAsync("dispose");
                await listener.DisposeAsync();
            }

            if (module is not null)
            {
                await module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // The page is gone with its JavaScript; there is nothing left to remove.
        }
    }
}
