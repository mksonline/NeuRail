using System.Reflection;
using Bunit;
using Flowchemy.Web.Client.Api;
using Flowchemy.Web.Client.Layout;
using Flowchemy.Web.Client.Pages;
using Flowchemy.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor.Extensions;

namespace Flowchemy.Web.Client.Tests.Pages;

/// <summary>
/// A project's page as the owner's design shows it (Q10, R1.24): the editor's own top bar with rename, the save state,
/// Save and the project settings menu, and the canvas with its buttons until the editor arrives in M4.
/// </summary>
public sealed class ProjectPageTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectPageTests() => _project = Api.AddProject("Hello World", "First try", category: "Demos");

    [Fact]
    public void Page_UsesTheFullWindowEditorLayout()
    {
        Assert.Equal(typeof(EditorLayout), typeof(ProjectPage).GetCustomAttribute<LayoutAttribute>()?.LayoutType);
    }

    [Fact]
    public void Render_Prerendering_ShowsLoadingAndCallsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderPage();

        Assert.NotNull(cut.Find("#loading"));
        Assert.Empty(Api.Calls);
    }

    [Fact]
    public void Render_Project_ShowsTheTopBarAndAnEmptyCanvas()
    {
        var cut = RenderPage();

        Assert.Equal("Hello World", cut.Find("h1#name").TextContent);
        var back = cut.Find("#back");
        Assert.Equal(("projects", "Back to projects"), (back.GetAttribute("href"), back.GetAttribute("aria-label")));
        Assert.Equal("All changes saved", cut.Find("#save-state").TextContent);
        Assert.True(cut.Find("button#save").HasAttribute("disabled"));
        Assert.NotNull(cut.Find("#empty-canvas"));
        Assert.Equal(
            ["Close the widget panel", "Check the workflow", "Open the run panel"],
            new[] { "#add-widget", "#check", "#run" }.Select(id => cut.Find(id).GetAttribute("aria-label")));
        Assert.Equal(
            ["Zoom in", "Zoom out", "Fit view", "Lock positions"],
            cut.FindAll(".controls button").Select(button => button.GetAttribute("aria-label")));
    }

    [Fact]
    public void Render_MissingProject_SaysItDoesntExist()
    {
        var cut = Render<ProjectPage>(parameters => parameters.Add(page => page.Id, Api.NextId()));

        Assert.Equal("This project doesn't exist, or it was deleted.", cut.Find("#error").TextContent.Trim());
        Assert.Empty(cut.FindAll("#loading"));
    }

    [Fact]
    public void Load_OtherFailure_ShowsTheServersMessage()
    {
        Api.FailWith(nameof(IFlowchemyApi.GetProjectAsync), new ApiException("The server answered 500.", 500));

        var cut = RenderPage();

        Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    [Theory]
    [InlineData("#check", "Check arrives in milestone M8 of this iteration.")]
    public void CanvasButton_NotBuiltYet_SaysWhenItArrives(string id, string message)
    {
        var cut = RenderPage();

        cut.Find($"button{id}").Click();

        Assert.Equal([message], SnackbarMessages);
    }

    [Fact]
    public void SettingsMenu_Opened_ListsTheProjectActions()
    {
        RenderHosts();
        var cut = RenderPage();

        cut.Find("button[aria-label='Project settings']").Click();

        Assert.Equal(
            ["Import", "Export", "Configuration", "Files", "Duplicate", "Save as template", "Delete project"],
            Popovers.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()));
    }

    [Theory]
    [InlineData("Save as template", "Save as template arrives in milestone M8 of this iteration.")]
    public void SettingsMenu_ActionNotBuiltYet_SaysWhenItArrives(string item, string message)
    {
        RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();

        MenuItem(item).Click();

        cut.WaitForAssertion(() => Assert.Equal([message], SnackbarMessages));
    }

    [Fact]
    public void SettingsMenu_Files_OpensTheProjectsFiles()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();

        MenuItem("Files").Click();

        dialogs.WaitForAssertion(() => Assert.Contains("Files of Hello World", dialogs.Markup, StringComparison.Ordinal));
        Assert.Contains($"GetFiles {_project.Id}", Api.Calls);
    }

    [Fact]
    public void SettingsMenu_Configuration_SavesTheTimeAndDefaultAssistant()
    {
        Api.AddAssistant("Reviewer");
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();

        MenuItem("Configuration").Click();
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#configuration-timeout")));
        dialogs.Find("#configuration-timeout").Change("45");
        dialogs.Find("#configuration-save").Click();

        cut.WaitForAssertion(() => Assert.Contains($"ConfigureProject {_project.Id}||45", Api.Calls));
    }

    [Theory]
    [InlineData("Files", "Files of Hello World")]
    [InlineData("Delete project", "Delete \"Hello World\"")]
    public void SettingsMenu_ItemWithADialog_ClosesTheMenuBeforeTheDialogOpens(string item, string dialogText)
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();

        MenuItem(item).Click();

        dialogs.WaitForAssertion(() => Assert.Contains(dialogText, dialogs.Markup, StringComparison.Ordinal));
        Assert.False(cut.FindComponent<MudBlazor.MudMenu>().Instance.GetState(menu => menu.Open));
    }

    [Fact]
    public void SettingsMenu_DeleteConfirmed_DeletesAndGoesBackToProjects()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();
        MenuItem("Delete project").Click();

        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.EndsWith("/projects", Navigation.Uri, StringComparison.Ordinal));
        Assert.Contains($"DeleteProject {_project.Id}", Api.Calls);
        Assert.True(Navigation.History.First().Options.ReplaceHistoryEntry);
    }

    [Fact]
    public void SettingsMenu_WhileTheDeleteRuns_IsDisabled()
    {
        var delete = new TaskCompletionSource();
        Api.DeleteProjectHold = delete.Task;
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();
        MenuItem("Delete project").Click();

        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.True(cut.Find("button[aria-label='Project settings']").HasAttribute("disabled")));
        Assert.True(cut.Find("#rename").HasAttribute("disabled"));
        delete.SetResult();
        cut.WaitForAssertion(() => Assert.EndsWith("/projects", Navigation.Uri, StringComparison.Ordinal));
        Assert.Single(Api.Calls, call => call.StartsWith("DeleteProject", StringComparison.Ordinal));
    }

    [Fact]
    public void SettingsMenu_DeleteKept_DeletesNothing()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();
        MenuItem("Delete project").Click();

        Button(dialogs, "Keep").Click();

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Delete project", dialogs.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteProject", StringComparison.Ordinal));
        Assert.Equal("Hello World", cut.Find("h1#name").TextContent);
    }

    [Fact]
    public void SettingsMenu_DeleteAlreadyGone_SaysSo()
    {
        Api.FailWith(nameof(IFlowchemyApi.DeleteProjectAsync), new ApiException("Not Found", 404));
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("button[aria-label='Project settings']").Click();
        MenuItem("Delete project").Click();

        Button(dialogs, "Delete").Click();

        cut.WaitForAssertion(() => Assert.Equal("This project no longer exists. Go back to Projects.", cut.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void Rename_Saved_ShowsTheNewName()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("#rename").Click();
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#project-description")));

        var description = dialogs.Find("#project-description");
        Assert.Equal("First try", description.GetAttribute("value") ?? description.TextContent);
        Assert.Equal("Demos", dialogs.Find("#project-category").GetAttribute("value"));
        dialogs.Find("#project-name").Input("Hello Flowchemy");
        dialogs.Find("#project-save").Click();

        cut.WaitForAssertion(() => Assert.Equal("Hello Flowchemy", cut.Find("h1#name").TextContent));
        Assert.Contains("UpdateProject Hello Flowchemy|First try|Demos", Api.Calls);
    }

    [Fact]
    public void Rename_Cancelled_KeepsTheName()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.Find("#rename").Click();
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#project-cancel")));

        dialogs.Find("#project-cancel").Click();

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#project-name")));
        Assert.Equal("Hello World", cut.Find("h1#name").TextContent);
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("UpdateProject", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProjectDialog_NoDialogService_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Flowchemy.Web.Client.Components.ProjectDialog.ShowAsync(null!, "New project", "Create"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Flowchemy.Web.Client.Components.ProjectDialog.ConfirmDeleteAsync(null!, "Hello World"));
    }

    private IRenderedComponent<ProjectPage> RenderPage() =>
        Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
}
