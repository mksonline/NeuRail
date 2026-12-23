using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.JSInterop;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>
/// The editor on the project page (M4, demo steps 5–8 and 20): load, the widget panel, the canvas, Save with its state
/// and Ctrl+S, a stale save (R1.14) and leaving with unsaved changes.
/// </summary>
public sealed class ProjectEditorTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectEditorTests()
    {
        _project = Api.AddProject("Hello World");
        Api.AddVariable("Tone", "cheerful");
        Api.Credentials.Add(new CredentialDto(Api.NextId(), "Echo", "echo", new Dictionary<string, string>(), HasSecret: false, IsLocal: true, FakeNeuRailApi.Now));
    }

    [Fact]
    public void Load_EmptyWorkflow_OpensThePanel()
    {
        var cut = RenderPage();

        Assert.NotNull(cut.Find("#empty-canvas"));
        Assert.NotNull(cut.Find("#widget-panel"));
        Assert.Equal("Close the widget panel", cut.Find("#add-widget").GetAttribute("aria-label"));
        Assert.Contains($"GetWorkflow {_project.Id}|main", Api.Calls);
        Assert.Contains("GetWidgets", Api.Calls);
    }

    [Fact]
    public void Load_Workflow_RendersCardsAndLinksWithThePanelClosed()
    {
        Api.Workflows[_project.Id] = (3, EditorModelTests.HelloWorld());

        var cut = RenderPage();

        Assert.Equal(["greeting", "tone", "template", "llm"], cut.FindAll(".card").Select(card => card.GetAttribute("data-node")));
        Assert.Equal(3, cut.FindAll("g[data-link]").Count);
        Assert.Empty(cut.FindAll("#widget-panel"));
        Assert.Empty(cut.FindAll("#empty-canvas"));
        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public void Load_Resources_FillThePickersAndChecks()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());

        var cut = RenderPage();

        // The tone widget refers to $var:Tone, which exists, so no card has a problem.
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".badge")));
        Assert.Contains("GetCredentials", Api.Calls);
        Assert.Contains("GetVariables |1|100", Api.Calls);
        Assert.Contains("GetApiKeys |1|100", Api.Calls);
    }

    [Fact]
    public void Load_ResourcesFail_EditorStillWorks()
    {
        Api.FailWith(nameof(INeuRailApi.GetCredentialsAsync), new ApiException("No.", 500));

        var cut = RenderPage();

        Assert.NotNull(cut.Find("#widget-panel"));
        Assert.Empty(cut.FindAll("#error"));
    }

    [Fact]
    public void Panel_ClickAWidget_AddsItMarksUnsavedAndClosesTheFloatingPanel()
    {
        var cut = RenderPage();

        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        Assert.Single(cut.FindAll(".card"));
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);
        Assert.False(cut.Find("button#save").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("#widget-panel"));
        cut.On("#add-widget", each => each.Click());
        Assert.NotNull(cut.Find("#widget-panel"));
    }

    [Fact]
    public void Panel_Pinned_DocksAndIsRemembered()
    {
        var cut = RenderPage();

        cut.On("#pin-panel", each => each.Click());

        Assert.Contains(Api.SavedPreferences, change => change.WidgetPanel == WidgetPanelMode.Docked);
        Assert.Contains("docked", cut.Find("#widget-panel").ClassName, StringComparison.Ordinal);
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        Assert.NotNull(cut.Find("#widget-panel"));
    }

    [Fact]
    public void Panel_ViewToggled_IsRememberedAndAppliesToCards()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        cut.On("#add-widget", each => each.Click());

        cut.On("#view-expert", each => each.Click());

        Assert.Contains(Api.SavedPreferences, change => change.EditorView == EditorView.Expert);
        Assert.NotEmpty(cut.FindAll("button.additional"));
    }

    [Fact]
    public void Panel_PreferenceNotSaved_SaysSoButApplies()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("No.", 500));
        var cut = RenderPage();

        cut.On("#pin-panel", each => each.Click());

        Assert.Equal(["Your choice applies here, but it couldn't be remembered."], SnackbarMessages);
    }

    [Fact]
    public void Panel_PreferenceWithExpiredSession_GoesToSignIn()
    {
        Api.FailWith(nameof(INeuRailApi.SavePreferencesAsync), new ApiException("Sign in.", ApiException.Unauthorized));
        var cut = RenderPage();

        cut.On("#view-expert", each => each.Click());

        Assert.Contains("account/login", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_SendsTheWorkflowWithItsVersion()
    {
        Api.Workflows[_project.Id] = (3, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        cut.FindComponent<WorkflowCanvas>().Instance.NodeMoved("llm", 480, 240);

        cut.On("button#save", each => each.Click());

        var save = Assert.Single(Api.SavedWorkflows);
        Assert.Equal(3, save.Version);
        Assert.Equal(new Position(480, 240), save.Document.Widgets.Single(widget => widget.Id == "llm").Position);
        Assert.Equal(["greeting", "tone", null], save.Document.Links.Select(link => link.Name));
        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
        Assert.True(cut.Find("button#save").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Save_Twice_SendsTheNewVersion()
    {
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        cut.On("button#save", each => each.Click());
        cut.On("#add-widget", each => each.Click());
        cut.On("[data-widget='flowchemy.text-output']", each => each.Click());

        await cut.InvokeAsync(() => cut.FindComponent<CommandShortcut>().Instance.PressedAsync());

        Assert.Equal([1, 2], Api.SavedWorkflows.Select(save => save.Version));
    }

    [Fact]
    public async Task Save_NothingChanged_SendsNothing()
    {
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<CommandShortcut>().Instance.PressedAsync());

        Assert.Empty(Api.SavedWorkflows);
    }

    [Fact]
    public void Save_WhileRunning_SaysSavingAndBlocksAnother()
    {
        var hold = new TaskCompletionSource();
        Api.SaveWorkflowHold = hold.Task;
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        cut.On("button#save", each => each.Click());

        Assert.Equal("Saving…", cut.Find("#save-state").TextContent);
        Assert.True(cut.Find("button#save").HasAttribute("disabled"));
        hold.SetResult();
        cut.WaitForAssertion(() => Assert.Equal("All changes saved", cut.Find("#save-state").TextContent));
    }

    [Fact]
    public void Save_ChangedWhileSaving_StaysUnsaved()
    {
        var hold = new TaskCompletionSource();
        Api.SaveWorkflowHold = hold.Task;
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        cut.On("button#save", each => each.Click());

        cut.On(_ => cut.FindComponent<WorkflowCanvas>().Instance.NodeMoved("text-input", 480, 480));
        hold.SetResult();

        cut.WaitForAssertion(() => Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent));
    }

    [Fact]
    public void Save_Stale_ShowsTheConflictAndReloadGetsTheLatest()
    {
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        Api.Workflows[_project.Id] = (5, EditorModelTests.HelloWorld());

        cut.On("button#save", each => each.Click());

        Assert.NotNull(cut.Find("#conflict"));
        Assert.Equal("Not saved", cut.Find("#save-state").TextContent);
        Assert.True(cut.Find("button#save").HasAttribute("disabled"));
        cut.On("#reload", each => each.Click());
        Assert.Empty(cut.FindAll("#conflict"));
        Assert.Equal(4, cut.FindAll(".card").Count);
        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public void Save_Fails_ShowsWhyAndKeepsTheChanges()
    {
        Api.FailWith(nameof(IEditorApi.SaveWorkflowAsync), new ApiException("The workflow has problems.", 400));
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        cut.On("button#save", each => each.Click());

        Assert.Equal("The workflow has problems.", cut.Find("#error").TextContent.Trim());
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public async Task Canvas_LinkRefused_ShowsTheHint()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<WorkflowCanvas>().Instance.LinkDropped("llm", "response", "template", "input", null));

        // R4.16: the message names the route by the widgets' labels and suggests a frame; the route lights up.
        Assert.Equal(
            ["This link would make a loop: Greeting → LLM Chat → Greeting. To repeat steps, put them in a frame: add For Each or Repeat Until and drop the steps into it."],
            SnackbarMessages);
        Assert.Equal(["template", "llm"], cut.FindAll(".card.loop-route").Select(card => card.GetAttribute("data-node")));
        Assert.Single(cut.FindAll("g.link.loop-route"));
    }

    [Fact]
    public void Open_WorkflowWithUpgradedWidgets_SaysSoAndSaveKeepsTheUpgrade()
    {
        // R4.17: no version change is silent. Opening lists what was upgraded; the stored copy changes only on Save.
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        Api.WorkflowUpgrades[_project.Id] =
        [
            new CheckIssueDto("llm", NeuRail.Core.Validation.ValidationIssue.Info(
                NeuRail.Core.Validation.IssueCodes.WidgetMigrated, "Widget \"llm\" was version 1 and is now version 2. Its Store moved.", "None needed; save or export to keep the new version.")),
        ];

        var cut = RenderPage();

        Assert.Equal([ProjectPage.UpgradeNotice(1)], SnackbarMessages);
        Assert.Contains("Its Store moved.", cut.Find("[data-node=llm] .issues-badge").GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);
        Assert.Empty(Api.SavedWorkflows);

        cut.On("button#save", each => each.Click());

        Assert.Single(Api.SavedWorkflows);
        cut.WaitForAssertion(() => Assert.Equal("All changes saved", cut.Find("#save-state").TextContent));
        Assert.DoesNotContain("Its Store moved.", cut.Find("[data-node=llm]").InnerHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void UpgradeNotice_CountsTheWidgets()
    {
        Assert.StartsWith("1 widget was upgraded to its new version on opening.", ProjectPage.UpgradeNotice(1), StringComparison.Ordinal);
        Assert.StartsWith("3 widgets were upgraded to their new versions on opening.", ProjectPage.UpgradeNotice(3), StringComparison.Ordinal);
        Assert.EndsWith("until then the stored workflow is unchanged.", ProjectPage.UpgradeNotice(3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Canvas_LinkDropped_AddsTheLink()
    {
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());
        cut.On("#add-widget", each => each.Click());
        cut.On("[data-widget='flowchemy.text-output']", each => each.Click());

        await cut.InvokeAsync(() => cut.FindComponent<WorkflowCanvas>().Instance.LinkDropped("text-input", "text", "text-output", "text", null));

        Assert.Single(cut.FindAll("g[data-link]"));
        Assert.Empty(SnackbarMessages);
    }

    [Fact]
    public void Canvas_SelectAndDelete_RemovesTheLinkThenTheWidget()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        var canvas = cut.FindComponent<WorkflowCanvas>();

        cut.On(screen => screen.FindAll("g[data-link]")[2].Click());
        Assert.Contains("selected", cut.FindAll("g[data-link]")[2].ClassName, StringComparison.Ordinal);
        cut.On(_ => canvas.Instance.DeletePressed());
        Assert.Equal(2, cut.FindAll("g[data-link]").Count);

        cut.On("[data-node=llm]", each => each.Click());
        Assert.Contains("selected", cut.Find("[data-node=llm]").ClassName, StringComparison.Ordinal);
        cut.On(_ => canvas.Instance.DeletePressed());
        Assert.Empty(cut.FindAll("[data-node=llm]"));
    }

    [Fact]
    public void Canvas_LinkDeleteButtonAndBackgroundClick()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        var canvas = cut.FindComponent<WorkflowCanvas>();

        cut.On(screen => screen.FindAll("g[data-link]")[0].Click());
        cut.On(_ => canvas.Instance.BackgroundClicked());
        Assert.Empty(cut.FindAll("#link-delete"));

        cut.On(screen => screen.FindAll("g[data-link]")[0].Click());
        cut.On("#link-delete", each => each.Click());
        Assert.Equal(2, cut.FindAll("g[data-link]").Count);
        cut.On(_ => canvas.Instance.DeletePressed());
        Assert.Equal(4, cut.FindAll(".card").Count);
    }

    [Fact]
    public async Task Canvas_LinkReleased_PickedWidgetIsAddedLinked()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        var canvas = cut.FindComponent<WorkflowCanvas>();

        await cut.InvokeAsync(() => canvas.Instance.LinkReleased("llm", "response", 600, 300, 40, 50));

        Assert.Equal("Add a widget that takes text", cut.Find("#link-picker .picker-head span").TextContent);
        Assert.Contains("left: 40px; top: 50px;", cut.Find("#link-picker").GetAttribute("style"), StringComparison.Ordinal);
        Assert.DoesNotContain(cut.FindAll("#link-picker .picker-item"), item => item.GetAttribute("data-widget") == TestWidgets.TextInput.TypeId);
        cut.On($"#link-picker [data-widget='{TestWidgets.TextOutput.TypeId}']", each => each.Click());

        Assert.Empty(cut.FindAll("#link-picker"));
        Assert.Equal(5, cut.FindAll(".card").Count);
        Assert.Contains("LLM Chat · Response → Text Output · Text (text)", cut.FindAll("g[data-link]").Select(link => link.GetAttribute("data-label")));
        Assert.Contains("selected", cut.Find("[data-node=text-output]").ClassName, StringComparison.Ordinal);
        Assert.Equal("Unsaved changes", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public async Task Canvas_LinkPicker_SearchThenEnterAddsTheFirstWidget()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<WorkflowCanvas>().Instance.LinkReleased("llm", "response", 600, 300, 40, 50));
        cut.On("#link-picker-search", each => each.Input("OUTPUT"));
        Assert.Equal([TestWidgets.TextOutput.TypeId], cut.FindAll("#link-picker .picker-item").Select(item => item.GetAttribute("data-widget")));
        cut.On("#link-picker-search", each => each.KeyDown("Enter"));

        Assert.Empty(cut.FindAll("#link-picker"));
        Assert.Single(cut.FindAll("[data-node=text-output]"));
    }

    [Fact]
    public async Task Canvas_LinkPicker_EscapeCloseDismissAndBackground_AddNothing()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        var canvas = cut.FindComponent<WorkflowCanvas>();
        Task Open() => cut.InvokeAsync(() => canvas.Instance.LinkReleased("llm", "response", 600, 300, 40, 50));

        // The picker's key and close handlers are async, so the picker can go after KeyDown or Click returns (Iteration 4 close).
        await Open();
        cut.On("#link-picker", each => each.KeyDown("Escape"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-picker")));

        await Open();
        cut.On("#link-picker .picker-close", each => each.Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#link-picker")));

        await Open();
        await cut.InvokeAsync(canvas.Instance.PickerDismissed);
        Assert.Empty(cut.FindAll("#link-picker"));

        await Open();
        await cut.InvokeAsync(canvas.Instance.BackgroundClicked);
        Assert.Empty(cut.FindAll("#link-picker"));
        Assert.Equal(4, cut.FindAll(".card").Count);
        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public void Canvas_Ports_HollowUntilLinkedAndOutputsTakeTheFocus()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();
        Assert.Empty(cut.FindAll(".port.in.open"));
        var output = cut.Find("[data-node=greeting] [data-port-out]");
        Assert.Equal(("0", "button"), (output.GetAttribute("tabindex"), output.GetAttribute("role")));

        cut.On(screen => screen.FindAll("g[data-link]").Single(link => link.GetAttribute("data-to") == "llm.prompt").Click());
        cut.On("#link-delete", each => each.Click());

        var input = cut.Find("[data-node=llm] [data-port-in]");
        Assert.Contains("open", input.ClassName, StringComparison.Ordinal);
        Assert.Equal("-1", input.GetAttribute("tabindex"));
    }

    [Fact]
    public void Canvas_ViewportChange_IsSavedButNotAChange()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld());
        var cut = RenderPage();

        cut.FindComponent<WorkflowCanvas>().Instance.ViewportChanged(12, 34, 0.5);

        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
    }

    [Fact]
    public void Canvas_Lock_TogglesTheButton()
    {
        var cut = RenderPage();

        cut.On("button#lock", each => each.Click());

        Assert.Equal(("Unlock positions", "true"), (cut.Find("#lock").GetAttribute("aria-label"), cut.Find("#lock").GetAttribute("aria-pressed")));
        Assert.Contains("locked", cut.Find("#canvas").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Canvas_Module_GetsTheViewportAndTheButtonsCallIt()
    {
        Api.Workflows[_project.Id] = (1, EditorModelTests.HelloWorld() with { Viewport = new Viewport(10, 20, 0.75) });
        var module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        var canvas = module.SetupModule(invocation => invocation.Identifier == "attach");
        var cut = RenderPage();

        cut.On("button#zoom-in", each => each.Click());
        cut.On("button#zoom-out", each => each.Click());
        cut.On("button#fit", each => each.Click());
        cut.On("button#lock", each => each.Click());

        var attach = module.VerifyInvoke("attach");
        Assert.Contains("zoom = 0.75", attach.Arguments[2]!.ToString(), StringComparison.Ordinal);
        Assert.Equal(1.2, (double)canvas.VerifyInvoke("zoomBy", calledTimes: 2)[0].Arguments[0]!);
        canvas.VerifyInvoke("fit");
        Assert.Equal(true, canvas.VerifyInvoke("setLocked").Arguments[0]);
        Assert.NotEmpty(canvas.Invocations["refresh"]);
    }

    [Fact]
    public async Task Canvas_AddAtCentre_UsesTheModulesCentre()
    {
        var module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        var canvas = module.SetupModule(invocation => invocation.Identifier == "attach");
        canvas.Setup<CanvasPoint?>("centre").SetResult(new CanvasPoint(1000, 500));
        var cut = RenderPage();

        await cut.InvokeAsync(() => cut.FindComponent<WorkflowCanvas>().Instance.AddAtCentreAsync("flowchemy.text-input"));

        Assert.StartsWith("left: 840px; top: 432px;", cut.Find(".card").GetAttribute("style"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Canvas_Disposed_DetachesTheModule()
    {
        var module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        var canvas = module.SetupModule(invocation => invocation.Identifier == "attach");
        canvas.SetupVoid("dispose").SetVoidResult();
        RenderPage();

        await DisposeComponentsAsync();

        canvas.VerifyInvoke("dispose");
    }

    [Fact]
    public async Task Canvas_DisposedWhenThePageIsGone_IsQuiet()
    {
        var module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        var canvas = module.SetupModule(invocation => invocation.Identifier == "attach");
        canvas.SetupVoid("dispose").SetException(new JSDisconnectedException("Gone."));
        RenderPage();

        await DisposeComponentsAsync();
    }

    [Fact]
    public void Canvas_DropFromThePanel_AddsWhereDropped()
    {
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.llm-chat']", each => each.DragStart());

        cut.On("#canvas", each => each.Drop(new Microsoft.AspNetCore.Components.Web.DragEventArgs { OffsetX = 400, OffsetY = 300 }));
        cut.On("#canvas", each => each.Drop(new Microsoft.AspNetCore.Components.Web.DragEventArgs { OffsetX = 400, OffsetY = 300 }));

        var card = Assert.Single(cut.FindAll(".card"));
        Assert.StartsWith("left: 240px; top: 288px;", card.GetAttribute("style"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Leave_WithUnsavedChanges_AsksAndStaysOnRequest()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        Navigation.NavigateTo("projects");
        dialogs.WaitForAssertion(() => Assert.Contains("Leave without saving?", dialogs.Markup, StringComparison.Ordinal));
        await ClickButtonAsync(dialogs, "Stay");

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Leave without saving?", dialogs.Markup, StringComparison.Ordinal));
        Assert.EndsWith($"projects/{_project.Id}", Navigation.Uri, StringComparison.Ordinal);
        Assert.NotNull(cut.Find(".card"));
    }

    [Fact]
    public async Task Leave_WithUnsavedChanges_LeavesOnRequest()
    {
        // The navigation finishes when the dialog's result reaches the page's handler, after the click returns and
        // without another render to wait for, so the test waits for the navigation itself. bUnit raises that
        // LocationChanged off the renderer's dispatcher, where the dialog provider's and other earlier handlers can throw
        // and stop the event, so the test subscribes before anything renders.
        var navigated = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Navigation.LocationChanged += (_, args) =>
        {
            if (args.Location.EndsWith("/projects", StringComparison.Ordinal))
            {
                navigated.TrySetResult(args.Location);
            }
        };
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("[data-widget='flowchemy.text-input']", each => each.Click());

        Navigation.NavigateTo("projects");
        await ClickButtonAsync(dialogs, "Leave");

        var location = await navigated.Task.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        Assert.EndsWith("/projects", location, StringComparison.Ordinal);
        Assert.EndsWith("/projects", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Leave_Saved_DoesntAsk()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();

        cut.On(_ => Navigation.NavigateTo("projects"));

        Assert.DoesNotContain("Leave without saving?", dialogs.Markup, StringComparison.Ordinal);
        Assert.EndsWith("/projects", Navigation.Uri, StringComparison.Ordinal);
    }

    private IRenderedComponent<ProjectPage> RenderPage()
    {
        Navigation.NavigateTo($"projects/{_project.Id}");
        return Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
    }

}
