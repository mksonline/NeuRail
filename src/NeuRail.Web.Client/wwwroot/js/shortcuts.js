// NeuRail keyboard shortcuts (DEC-035). Besides the canvas module (canvas.js), this is the only JavaScript the app has:
// Blazor can't listen to keys pressed anywhere on the page, which a shortcut such as Ctrl+F needs.

/**
 * Moves the focus to an element when Ctrl (or Cmd on a Mac) and a key are pressed anywhere on the page, instead of
 * the browser's own action for those keys. The browser keeps the keys while a dialog is open, so the focus stays in
 * the dialog, and when the element already has the focus, so pressing Ctrl+F twice opens the browser's own find.
 * @param {string} key The key, such as "f".
 * @param {string} targetId The id of the element to focus, such as a search box.
 * @returns {{ dispose: () => void }} Call dispose to stop listening.
 */
export function focusOnShortcut(key, targetId) {
    const wanted = key.toLowerCase();
    const handler = event => {
        if (!(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey || (event.key || "").toLowerCase() !== wanted) {
            return;
        }

        const target = document.getElementById(targetId);
        if (!target || target === document.activeElement || document.querySelector('[role="dialog"], [aria-modal="true"]')) {
            return;
        }

        event.preventDefault();
        target.focus();
        if (typeof target.select === "function") {
            target.select();
        }
    };

    document.addEventListener("keydown", handler);
    return { dispose: () => document.removeEventListener("keydown", handler) };
}

/**
 * Calls a .NET method when Ctrl (or Cmd on a Mac) and a key are pressed anywhere on the page, instead of the
 * browser's own action for those keys, such as Ctrl+S for Save. The browser keeps the keys while a dialog is open.
 * @param {string} key The key, such as "s".
 * @param {any} dotnet The .NET object to call.
 * @param {string} method The name of its [JSInvokable] method, which takes no arguments.
 * @param {boolean} shift Whether Shift is pressed with them.
 * @param {boolean} leavesTyping Whether the browser keeps the keys in a field with typing of its own to take back: any
 *     field but one marked data-settled, which holds nothing that isn't saved yet.
 * @returns {{ dispose: () => void }} Call dispose to stop listening.
 */
export function invokeOnShortcut(key, dotnet, method, shift = false, leavesTyping = false) {
    const wanted = key.toLowerCase();
    const handler = event => {
        if (!(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey !== shift || (event.key || "").toLowerCase() !== wanted
            || document.querySelector('[role="dialog"], [aria-modal="true"]')) {
            return;
        }

        const field = document.activeElement?.closest("input:not([type=checkbox], [type=radio]), textarea, [contenteditable=true]");
        if (leavesTyping && field && !field.hasAttribute("data-settled")) {
            return;
        }

        event.preventDefault();
        dotnet.invokeMethodAsync(method);
    };

    document.addEventListener("keydown", handler);
    return { dispose: () => document.removeEventListener("keydown", handler) };
}
