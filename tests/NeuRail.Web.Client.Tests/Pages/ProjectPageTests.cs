using System.Reflection;
using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Layout;
using NeuRail.Web.Client.Pages;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using MudBlazor.Extensions;

namespace NeuRail.Web.Client.Tests.Pages;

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
            ["Zoom in", "Zoom out", "Fit view", "Collapse all cards", "Expand all cards", "Lock positions", "Undo a fix"],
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
        Api.FailWith(nameof(INeuRailApi.GetProjectAsync), new ApiException("The server answered 500.", 500));

        var cut = RenderPage();

        Assert.Equal("The server answered 500.", cut.Find("#error").TextContent.Trim());
    }

    [Fact]
    public void SettingsMenu_Opened_ListsTheProjectActions()
    {
        RenderHosts();
        var cut = RenderPage();

        cut.On("button[aria-label='Project settings']", each => each.Click());

        Assert.Equal(
            ["Import", "Export", "Configuration", "Files", "History", "Duplicate", "Save as template", "Delete project"],
            Popovers.FindAll(".mud-menu-item").Select(item => item.TextContent.Trim()));
    }

    [Fact]
    public void SettingsMenu_Files_OpensTheProjectsFiles()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());

        ClickMenuItem("Files");

        dialogs.WaitForAssertion(() => Assert.Contains("Files of Hello World", dialogs.Markup, StringComparison.Ordinal));
        Assert.Contains($"GetFiles {_project.Id}", Api.Calls);
    }

    [Fact]
    public void SettingsMenu_HistoryRestore_SavesTheOldVersionAndReloadsIt()
    {
        var old = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [new WidgetNode { Id = "a", Type = TestWidgets.TextInput.TypeId, Version = 1, Position = new Position(0, 0) }] };
        Api.WorkflowVersions[_project.Id] =
        [
            new WorkflowVersionDetailDto(new WorkflowVersionDto(1, FakeNeuRailApi.Now, "ada"), old),
            new WorkflowVersionDetailDto(new WorkflowVersionDto(2, FakeNeuRailApi.Now, "ada") { Current = true }, new WorkflowDocument { Id = "main", Name = "Main" }),
        ];
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());

        ClickMenuItem("History");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#restore-1")));
        dialogs.On("#restore-1", each => each.Click());

        // Restore is a save of the old content (R8.5): sent with the stored version the page has, then the page reloads.
        cut.WaitForAssertion(() => Assert.Contains($"RestoreWorkflowVersion {_project.Id}|1|1", Api.Calls));
        cut.WaitForAssertion(() => Assert.Equal(2, Api.Calls.Count(call => call == $"GetWorkflow {_project.Id}|main")));
        Assert.Equal("a", Assert.Single(Api.Workflows[_project.Id].Document.Widgets).Id);
    }

    [Fact]
    public void SettingsMenu_Configuration_SavesTheTimeAndDefaultAssistant()
    {
        Api.AddAssistant("Reviewer");
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());

        ClickMenuItem("Configuration");
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#configuration-timeout")));
        dialogs.On("#configuration-timeout", each => each.Change("45"));
        dialogs.On("#configuration-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"ConfigureProject {_project.Id}||45", Api.Calls));
    }

    [Theory]
    [InlineData("Files", "Files of Hello World")]
    [InlineData("Delete project", "Delete \"Hello World\"")]
    public void SettingsMenu_ItemWithADialog_ClosesTheMenuBeforeTheDialogOpens(string item, string dialogText)
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());

        ClickMenuItem(item);

        dialogs.WaitForAssertion(() => Assert.Contains(dialogText, dialogs.Markup, StringComparison.Ordinal));
        Assert.False(cut.FindComponent<MudBlazor.MudMenu>().Instance.GetState(menu => menu.Open));
    }

    [Fact]
    public void SettingsMenu_DeleteConfirmed_DeletesAndGoesBackToProjects()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());
        ClickMenuItem("Delete project");

        ClickButton(dialogs, "Delete");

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
        cut.On("button[aria-label='Project settings']", each => each.Click());
        ClickMenuItem("Delete project");

        ClickButton(dialogs, "Delete");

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
        cut.On("button[aria-label='Project settings']", each => each.Click());
        ClickMenuItem("Delete project");

        ClickButton(dialogs, "Keep");

        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Delete project", dialogs.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("DeleteProject", StringComparison.Ordinal));
        Assert.Equal("Hello World", cut.Find("h1#name").TextContent);
    }

    [Fact]
    public void SettingsMenu_DeleteAlreadyGone_SaysSo()
    {
        Api.FailWith(nameof(INeuRailApi.DeleteProjectAsync), new ApiException("Not Found", 404));
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("button[aria-label='Project settings']", each => each.Click());
        ClickMenuItem("Delete project");

        ClickButton(dialogs, "Delete");

        cut.WaitForAssertion(() => Assert.Equal("This project no longer exists. Go back to Projects.", cut.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void Rename_Saved_ShowsTheNewName()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("#rename", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#project-description")));

        var description = dialogs.Find("#project-description");
        Assert.Equal("First try", description.GetAttribute("value") ?? description.TextContent);
        Assert.Equal("Demos", dialogs.Find("#project-category").GetAttribute("value"));
        dialogs.On("#project-name", each => each.Input("Hello NeuRail"));
        dialogs.On("#project-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Hello NeuRail", cut.Find("h1#name").TextContent));
        Assert.Contains("UpdateProject Hello NeuRail|First try|Demos", Api.Calls);
    }

    [Fact]
    public void Rename_Cancelled_KeepsTheName()
    {
        var dialogs = RenderHosts();
        var cut = RenderPage();
        cut.On("#rename", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.NotNull(dialogs.Find("#project-cancel")));

        dialogs.On("#project-cancel", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#project-name")));
        Assert.Equal("Hello World", cut.Find("h1#name").TextContent);
        Assert.DoesNotContain(Api.Calls, call => call.StartsWith("UpdateProject", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProjectDialog_NoDialogService_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => NeuRail.Web.Client.Components.ProjectDialog.ShowAsync(null!, "New project", "Create"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => NeuRail.Web.Client.Components.ProjectDialog.ConfirmDeleteAsync(null!, "Hello World"));
    }

    private IRenderedComponent<ProjectPage> RenderPage() =>
        Render<ProjectPage>(parameters => parameters.Add(page => page.Id, _project.Id));
}
