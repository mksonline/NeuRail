using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Focuses an element when Ctrl (Cmd on a Mac) and a key are pressed anywhere on the page, such as Ctrl+F for the
/// project search (R1.13). <see cref="TargetId"/> is read once, when it starts listening.
/// </summary>
public sealed class FocusShortcut : KeyboardShortcut
{
    /// <summary>The id of the element to focus.</summary>
    [Parameter]
    [EditorRequired]
    public string TargetId { get; set; } = string.Empty;

    /// <inheritdoc />
    protected override ValueTask<IJSObjectReference> ListenAsync(IJSObjectReference module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.InvokeAsync<IJSObjectReference>("focusOnShortcut", Key, TargetId);
    }
}
