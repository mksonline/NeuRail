using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace NeuRail.Web.Client.Tests.Components;

/// <summary>A project's files (R1.15) in the dialog the project settings menu opens: rules, upload, list and delete.</summary>
public sealed class ProjectFilesDialogTests : ClientTestContext
{
    private readonly ProjectDto _project;

    public ProjectFilesDialogTests() => _project = Api.AddProject("Hello World");

    [Fact]
    public void Open_NoFiles_ShowsTheServersRulesAndSaysThereAreNone()
    {
        var (dialogs, _) = Open();

        Assert.Contains("Files of Hello World", dialogs.Markup, StringComparison.Ordinal);
        Assert.Equal("Files of type .md, .txt, up to 20 MB.", dialogs.Find("#rules").TextContent);
        Assert.Equal(".md,.txt", dialogs.Find("#upload").GetAttribute("accept"));
        Assert.Equal("No files yet.", dialogs.Find("#no-files").TextContent);
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(3 * 1024 * 1024, "3 MB")]
    public void Open_Files_ListsThemWithTheirSize(long length, string size)
    {
        Api.AddFile(_project.Id, "notes.md", length);

        var (dialogs, _) = Open();

        Assert.Contains($"notes.md ({size})", dialogs.Find("#files").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Upload_SmallFile_SendsItAndListsIt()
    {
        var (dialogs, _) = Open();

        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("# Hello", "notes.md"));

        dialogs.WaitForAssertion(() => Assert.Contains("notes.md", dialogs.Find("#files").TextContent, StringComparison.Ordinal));
        var upload = Assert.Single(Api.Uploads);
        Assert.Equal((_project.Id, "notes.md"), (upload.ProjectId, upload.FileName));
        Assert.Equal("# Hello"u8.ToArray(), upload.Content);
    }

    [Fact]
    public void Upload_FileOverTheServersLimit_IsRefusedWithoutSending()
    {
        Api.Limits = new LimitsDto(1024, [".md"]);
        var (dialogs, _) = Open();

        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(new byte[1025], "big.md"));

        dialogs.WaitForAssertion(() => Assert.Equal("The file is larger than 1 KB.", dialogs.Find("#error").TextContent.Trim()));
        Assert.Empty(Api.Uploads);
    }

    [Fact]
    public void Upload_ServerRefuses_ShowsTheMessage()
    {
        Api.FailWith(nameof(INeuRailApi.UploadFileAsync), new ApiException("NeuRail can read only these file types: .md, .txt.", 400));
        var (dialogs, _) = Open();

        dialogs.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("data", "tool.md"));

        dialogs.WaitForAssertion(() => Assert.Equal("NeuRail can read only these file types: .md, .txt.", dialogs.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void DeleteFile_Existing_RemovesIt()
    {
        var file = Api.AddFile(_project.Id, "notes.md", 7);
        var (dialogs, _) = Open();

        dialogs.On($"#delete-{file.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("No files yet.", dialogs.Find("#no-files").TextContent));
        Assert.Contains($"DeleteFile {file.Id}", Api.Calls);
    }

    [Fact]
    public void DeleteFile_AlreadyGone_AsksToReload()
    {
        var file = Api.AddFile(_project.Id, "notes.md", 7);
        Api.FailWith(nameof(INeuRailApi.DeleteFileAsync), new ApiException("Not Found", 404));
        var (dialogs, _) = Open();

        dialogs.On($"#delete-{file.Id}", each => each.Click());

        dialogs.WaitForAssertion(() => Assert.Equal("This project or file no longer exists. Close this and reload the page.", dialogs.Find("#error").TextContent.Trim()));
    }

    [Fact]
    public void Open_LoadFails_ShowsTheServersMessage()
    {
        Api.FailWith(nameof(INeuRailApi.GetFilesAsync), new ApiException("The server answered 500.", 500));

        var (dialogs, _) = Open();

        Assert.Equal("The server answered 500.", dialogs.Find("#error").TextContent.Trim());
        Assert.Empty(dialogs.FindAll("#loading"));
    }

    [Fact]
    public async Task Close_Pressed_ClosesTheDialog()
    {
        var (dialogs, shown) = Open();

        dialogs.On("#files-close", each => each.Click());

        // Await the dialog's task: it can complete after the last render, which a render-driven wait would miss.
        await shown.WaitAsync(TimeSpan.FromSeconds(10), Xunit.TestContext.Current.CancellationToken);
        Assert.True(shown.IsCompletedSuccessfully);
        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll("#rules")));
    }

    [Fact]
    public async Task ShowAsync_NoDialogService_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ProjectFilesDialog.ShowAsync(null!, _project.Id, _project.Name));
    }

    // Opens the dialog the way the project settings menu does; the task completes when the dialog closes.
    private (IRenderedComponent<MudDialogProvider> Dialogs, Task Shown) Open()
    {
        var dialogs = RenderHosts();
        var service = Services.GetRequiredService<IDialogService>();
        var shown = dialogs.InvokeAsync(() => ProjectFilesDialog.ShowAsync(service, _project.Id, _project.Name));
        dialogs.WaitForAssertion(() => Assert.True(dialogs.FindAll("#rules, #error").Count > 0));
        return (dialogs, shown);
    }
}
