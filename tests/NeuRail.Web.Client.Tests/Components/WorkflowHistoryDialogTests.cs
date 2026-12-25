using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>A workflow's history (R8.5) in the dialog the project settings menu opens: the versions, what changed, and Restore.</summary>
public sealed class WorkflowHistoryDialogTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public WorkflowHistoryDialogTests() => _project = Api.AddProject("Hello World");

    private static WorkflowDocument One { get; } = new() { Id = "main", Name = "Main", Widgets = [Text("a", "Hello")] };

    private static WorkflowDocument Two { get; } = One with { Widgets = [Text("a", "Hello"), Text("b", "World")] };

    [Fact]
    public void Open_NoVersions_SaysWhenOneIsMade()
    {
        var (dialogs, _) = Open(One, dirty: false);

        Assert.Equal("No versions yet. Each save that changes the workflow makes one.", dialogs.Find("#no-versions").TextContent);
    }

    [Fact]
    public void Open_Versions_ListsThemNewestFirstWithWhoAndWhatIsCurrent()
    {
        AddVersions();

        var (dialogs, _) = Open(Two, dirty: false);

        var rows = dialogs.FindAll("#versions tbody tr");
        Assert.Equal(["version-2", "version-1"], rows.Select(row => row.Id));
        Assert.Contains("current", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("ada", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("unknown", rows[1].TextContent, StringComparison.Ordinal);

        // The editor has what the latest version has: nothing to list, and nothing to restore there.
        Assert.Equal("Nothing differs but, at most, the view.", dialogs.Find("#no-changes").TextContent);
        Assert.True(dialogs.Find("#restore-2").HasAttribute("disabled"));
        Assert.False(dialogs.Find("#restore-1").HasAttribute("disabled"));
    }

    [Fact]
    public void Compare_FromAnOlderVersion_ListsWhatChangedToTheEditor()
    {
        AddVersions();
        var (dialogs, _) = Open(Two, dirty: false);

        dialogs.On("#compare-1", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal(["Added Text Input (b)."], dialogs.FindAll("#changes li").Select(item => item.TextContent)));
        Assert.Equal("What changed from version 1 to the editor now", dialogs.Find("#changes").GetAttribute("aria-label"));
        Assert.Contains($"GetWorkflowVersion {_project.Id}|1", Api.Calls);
    }

    [Fact]
    public void Open_TheEditorHasUnsavedChanges_ListsThemAgainstTheLatestVersion()
    {
        AddVersions();

        var (dialogs, _) = Open(Two with { Widgets = [Two.Widgets[0]] }, dirty: true);

        Assert.Equal(["Removed Text Input (b)."], dialogs.FindAll("#changes li").Select(item => item.TextContent));
        Assert.Equal("removed", dialogs.Find("#changes li").ClassName);

        // With unsaved changes, restoring the current version is a way back to it.
        Assert.False(dialogs.Find("#restore-2").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Restore_AVersion_AnswersWithItsNumber()
    {
        AddVersions();
        var (dialogs, shown) = Open(Two, dirty: false);

        dialogs.On("#restore-1", each => each.Click());

        Assert.Equal(1, await shown.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Close_AnswersWithNothing()
    {
        AddVersions();
        var (dialogs, shown) = Open(Two, dirty: false);

        dialogs.On("#history-close", each => each.Click());

        Assert.Null(await shown.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Open_TheProjectIsGone_SaysSo()
    {
        Api.FailWith(nameof(IEditorApi.GetWorkflowHistoryAsync), new ApiException("Not Found", 404));

        var (dialogs, _) = Open(One, dirty: false);

        Assert.Equal("This project or version no longer exists. Close this and reload the page.", dialogs.Find("#error").TextContent.Trim());
    }

    private static WidgetNode Text(string id, string text) => new()
    {
        Id = id,
        Type = TestWidgets.TextInput.TypeId,
        Version = 1,
        Position = new NeuRail.Core.Model.Position(100, 100),
        Properties = new JsonObject { ["value"] = text },
    };

    private void AddVersions() => Api.WorkflowVersions[_project.Id] =
    [
        new WorkflowVersionDetailDto(new WorkflowVersionDto(1, FakeNeuRailApi.Now, null), One),
        new WorkflowVersionDetailDto(new WorkflowVersionDto(2, FakeNeuRailApi.Now, "ada") { Current = true }, Two),
    ];

    // Opens the dialog the way the project settings menu does; the task completes when the dialog closes.
    private (IRenderedComponent<MudDialogProvider> Dialogs, Task<int?> Shown) Open(WorkflowDocument current, bool dirty)
    {
        var dialogs = RenderHosts();
        var service = Services.GetRequiredService<IDialogService>();
        var shown = dialogs.InvokeAsync(() => WorkflowHistoryDialog.ShowAsync(service, _project.Id, current, TestWidgets.All, dirty));
        dialogs.WaitForAssertion(() => Assert.True(dialogs.FindAll("#no-versions, #no-changes, #changes, #error").Count > 0));
        return (dialogs, shown);
    }
}
