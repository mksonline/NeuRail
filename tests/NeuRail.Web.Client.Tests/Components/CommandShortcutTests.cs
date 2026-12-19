using Bunit;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>Ctrl+S for Save (demo step 8, DEC-035): the keyboard module calls back while the component is on the page.</summary>
public sealed class CommandShortcutTests : ClientTestContext
{
    [Fact]
    public async Task Render_InTheBrowser_ListensAndRunsTheCommand()
    {
        var module = JSInterop.SetupModule(KeyboardShortcut.ModulePath);
        module.SetupModule(invocation => invocation.Identifier == "invokeOnShortcut");
        var pressed = 0;

        var cut = Render<CommandShortcut>(parameters => parameters.Add(shortcut => shortcut.Key, "s").Add(shortcut => shortcut.OnPressed, () => pressed++));
        var call = module.VerifyInvoke("invokeOnShortcut");
        await cut.InvokeAsync(cut.Instance.PressedAsync);

        Assert.Equal("s", call.Arguments[0]);
        Assert.IsType<DotNetObjectReference<CommandShortcut>>(call.Arguments[1]);
        Assert.Equal(nameof(CommandShortcut.PressedAsync), call.Arguments[2]);
        Assert.Equal(1, pressed);
    }

    [Fact]
    public async Task Dispose_Listening_StopsListening()
    {
        var module = JSInterop.SetupModule(KeyboardShortcut.ModulePath);
        var listener = module.SetupModule(invocation => invocation.Identifier == "invokeOnShortcut");
        listener.SetupVoid("dispose").SetVoidResult();
        Render<CommandShortcut>(parameters => parameters.Add(shortcut => shortcut.Key, "s").Add(shortcut => shortcut.OnPressed, () => { }));

        await DisposeComponentsAsync();

        listener.VerifyInvoke("dispose");
    }
}
