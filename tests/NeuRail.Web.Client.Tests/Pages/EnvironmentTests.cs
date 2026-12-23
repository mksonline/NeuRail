using Bunit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Tests.TestDoubles;
using EnvironmentPage = NeuRail.Web.Client.Pages.Environment;

namespace NeuRail.Web.Client.Tests.Pages;

/// <summary>The Environment page: what the server found, how to install what is missing, and which widgets and workflows need each component.</summary>
public sealed class EnvironmentTests : ClientTestContext
{
    [Fact]
    public void Render_Components_ShowFoundAndMissingWithWhoNeedsThem()
    {
        Api.Environment = Data(new ToolsStatusDto(true, true, false, true, "3.12.6", null));

        var cut = Render<EnvironmentPage>();

        Assert.Contains("3.12.6 (python3)", cut.Find("#component-python").TextContent, StringComparison.Ordinal);
        Assert.Contains("Run Tool", cut.Find("#component-python").TextContent, StringComparison.Ordinal);
        Assert.Contains("Hello World / Main", cut.Find("#component-python").TextContent, StringComparison.Ordinal);
        Assert.Contains("Missing", cut.Find("#component-ocr").TextContent, StringComparison.Ordinal);
        Assert.Contains("Install Tesseract", cut.Find("#component-ocr").TextContent, StringComparison.Ordinal);
        Assert.Contains("None", cut.Find("#component-ocr").TextContent, StringComparison.Ordinal);
        Assert.Equal("Server: Windows", cut.Find("#platform").TextContent);
        Assert.Equal("Tools are on, and tools without network permission run cut off from the network.", cut.Find("#tools-status").TextContent);
    }

    [Theory]
    [InlineData(false, true, false, "Tools are turned off")]
    [InlineData(true, false, true, "tools without network permission run anyway")]
    [InlineData(true, false, false, "so only tools with network permission run")]
    public void Render_ToolsStatus_SaysHowToolsRun(bool enabled, bool isolation, bool allowWithout, string expected)
    {
        Api.Environment = Data(new ToolsStatusDto(enabled, isolation, allowWithout, true, null, null));

        var cut = Render<EnvironmentPage>();

        Assert.Contains(expected, cut.Find("#tools-status").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Refresh_AsksTheServerToDetectAgain()
    {
        Api.Environment = Data(Api.ToolsStatus);
        var cut = Render<EnvironmentPage>();

        cut.On("#refresh", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("GetEnvironment True", Api.Calls));
    }

    [Fact]
    public void Render_Member_SaysOnlyTheAdministratorSeesIt()
    {
        var cut = Render<EnvironmentPage>();

        cut.WaitForAssertion(() => Assert.Contains("Only the administrator", cut.Find("#error").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void StatusText_VersionAndCommand()
    {
        Assert.Equal("3.12.6 (python3)", EnvironmentPage.StatusText(Component("python", true, "3.12.6", "python3")));
        Assert.Equal("Found", EnvironmentPage.StatusText(Component("isolation", true, null, null)));
    }

    private static EnvironmentDto Data(ToolsStatusDto tools) => new(
        "Windows",
        [Component("python", true, "3.12.6", "python3", ["Run Tool"], ["Hello World / Main"]), Component("ocr", false, null, null, ["Document Loader"])],
        tools);

    private static EnvironmentComponentDto Component(
        string id, bool found, string? version, string? command, IReadOnlyList<string>? widgets = null, IReadOnlyList<string>? workflows = null) =>
        new(id, id, "Purpose", id == "ocr" ? "Install Tesseract OCR." : "Install it.", found, version, command, widgets ?? [], workflows ?? []);
}
