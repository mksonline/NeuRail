using Bunit;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>Ctrl+F and the like (R1.13, DEC-035): the keyboard module listens only while the component is on the page.</summary>
public sealed class FocusShortcutTests : ClientTestContext
{
    [Fact]
    public void Render_InTheBrowser_ListensForCtrlAndTheKey()
    {
        var module = JSInterop.SetupModule(FocusShortcut.ModulePath);
        module.SetupModule("focusOnShortcut", new object[] { "f", "search" });

        Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.TargetId, "search"));

        var call = module.VerifyInvoke("focusOnShortcut");
        Assert.Equal(["f", "search"], call.Arguments);
    }

    [Fact]
    public async Task Dispose_Listening_StopsListening()
    {
        var module = JSInterop.SetupModule(FocusShortcut.ModulePath);
        var listener = module.SetupModule("focusOnShortcut", new object[] { "s", "editor" });
        listener.SetupVoid("dispose");
        Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.Key, "s").Add(shortcut => shortcut.TargetId, "editor"));

        await DisposeComponentsAsync();

        listener.VerifyInvoke("dispose");
    }

    [Fact]
    public async Task Dispose_WhileTheModuleLoads_StopsListeningOnceItHasStarted()
    {
        // bUnit's interop can't hold back a module, so this test runs in its own context with a runtime that can.
        var runtime = new PendingImportJSRuntime();
        await using var context = new BunitContext();
        context.Services.AddSingleton<IJSRuntime>(runtime);
        context.SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
        context.Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.TargetId, "search"));

        await context.DisposeComponentsAsync();
        var listener = new RecordingJSObjectReference();
        var module = new RecordingJSObjectReference().Returns("focusOnShortcut", listener);
        runtime.FinishImport(module);
        await context.Renderer.Dispatcher.InvokeAsync(() => { });

        Assert.Equal([FocusShortcut.ModulePath], runtime.Imports);
        Assert.Equal(["dispose"], listener.Invocations);
        Assert.True(listener.Disposed);
        Assert.True(module.Disposed);
    }

    [Fact]
    public async Task Dispose_Twice_StopsListeningOnce()
    {
        var module = JSInterop.SetupModule(FocusShortcut.ModulePath);
        var listener = module.SetupModule("focusOnShortcut", new object[] { "f", "search" });
        listener.SetupVoid("dispose").SetVoidResult();
        var cut = Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.TargetId, "search"));

        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();

        Assert.Single(listener.Invocations["dispose"]);
    }

    [Fact]
    public async Task Dispose_PageAlreadyGone_IsQuiet()
    {
        var module = JSInterop.SetupModule(FocusShortcut.ModulePath);
        var listener = module.SetupModule("focusOnShortcut", new object[] { "f", "search" });
        listener.SetupVoid("dispose").SetException(new JSDisconnectedException("The page is gone."));
        Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.TargetId, "search"));

        var exception = await Record.ExceptionAsync(() => DisposeComponentsAsync());

        Assert.Null(exception);
    }

    [Fact]
    public async Task Render_Prerendering_LoadsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        Render<FocusShortcut>(parameters => parameters.Add(shortcut => shortcut.TargetId, "search"));
        await DisposeComponentsAsync();

        Assert.Empty(JSInterop.Invocations);
    }
}
